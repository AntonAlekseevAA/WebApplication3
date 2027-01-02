using GatewayService;
using GatewayService.Consumers;
using GatewayService.Data;
using GatewayService.Serialization;
using MassTransit;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using OpenTelemetry.Metrics;
using Refit;
using Scalar.AspNetCore;
using Serilog;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace WebApplication4
{
    public partial class Program
    {
        public static async Task Main(string[] args)
        {
            var builder = WebApplication.CreateBuilder(args);

            builder.Services.AddHttpContextAccessor();

            var authAuthority = builder.Configuration["Auth:Authority"] ?? "http://auth-service:8080";

            builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
                .AddJwtBearer(options =>
                {
                    options.Authority = authAuthority;
                    options.RequireHttpsMetadata = false;
                    options.MapInboundClaims = false;
                    options.TokenValidationParameters = new TokenValidationParameters
                    {
                        ValidateAudience = false,
                        ValidateIssuer = true,
                        ValidIssuers =
                        [
                            "http://auth-service:8080/",
                            "http://localhost:5050/"
                        ],
                        RoleClaimType = "role",
                        NameClaimType = "name"
                    };
                    options.IncludeErrorDetails = true;
                });

            builder.Services.AddAuthorizationBuilder()
                .AddPolicy("ManagerOnly", policy => policy.RequireRole("Manager"))
                .AddPolicy("SystemCleanupOnly", policy => policy.RequireRole("SystemCleanup"));

            builder.Host.UseSerilog((context, configuration) => configuration
            .ReadFrom.Configuration(context.Configuration)
            .Enrich.FromLogContext()
            .WriteTo.Console(outputTemplate:
                "[{Timestamp:HH:mm:ss} {Level:u3}] [{TraceId}] {Message:lj}{NewLine}{Exception}"));

            builder.Services.AddRefitClient<IMlServiceApi>()
                .ConfigureHttpClient(client =>
                {
                    client.BaseAddress = new Uri(builder.Configuration["Services:MlServiceUrl"] ?? "http://localhost:8080");
                    client.Timeout = TimeSpan.FromSeconds(10);
                })
                .AddStandardResilienceHandler();
            builder.Services.AddRefitClient<IOrderServiceApi>()
                .ConfigureHttpClient(client =>
                {
                    client.BaseAddress = new Uri(builder.Configuration["Services:OrderServiceUrl"] ?? "http://localhost:5052");
                    client.Timeout = TimeSpan.FromSeconds(10);
                })
                .AddStandardResilienceHandler();

            builder.Services.AddSingleton<BatchingClassifierService>();
            builder.Services.AddHostedService(sp => sp.GetRequiredService<BatchingClassifierService>());
            builder.Services.AddScoped<IIntakeService, IntakeService>();

            builder.Services.AddDbContext<GatewayDbContext>(opts =>
                opts.UseNpgsql(builder.Configuration.GetConnectionString("DefaultConnection")));
            builder.Services.AddHostedService<IntakeOutboxProcessorJob>();

            builder.Services.AddSingleton<GatewayMetrics>();

            builder.Services.AddOpenTelemetry()
            .WithMetrics(metrics => metrics
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddMeter(GatewayMetrics.MeterName)
                .AddPrometheusExporter());

            builder.Services.AddSingleton<IJsonTypeInfoResolver>(sp =>
            {
                var httpContextAccessor = sp.GetRequiredService<IHttpContextAccessor>();
                return new DefaultJsonTypeInfoResolver
                {
                    Modifiers = { ProtectedIntakeFieldModifier.CreateModifier(httpContextAccessor) }
                };
            });

            builder.Services.AddOptions<Microsoft.AspNetCore.Http.Json.JsonOptions>()
                .Configure<IHttpContextAccessor>((options, accessor) =>
                {
                    options.SerializerOptions.TypeInfoResolver = new DefaultJsonTypeInfoResolver
                    {
                        Modifiers = { ProtectedIntakeFieldModifier.CreateModifier(accessor) }
                    };
                });

            // Add services to the container.

            builder.Services.AddControllers();
            // Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
            builder.Services.AddOpenApi();

            builder.Services.AddMassTransit(x =>
            {
                x.AddConsumer<OrderStatusChangedConsumer>();

                var rabbitMqConnectionString = builder.Configuration.GetConnectionString("RabbitMq")
                    ?? throw new InvalidOperationException("Строка подключения RabbitMq не найдена");

                x.UsingRabbitMq((context, cfg) =>
                {
                    cfg.Host(rabbitMqConnectionString);
                    cfg.ConfigureEndpoints(context);
                });
            });

            var app = builder.Build();

            app.UseAuthentication();
            app.UseAuthorization();

            app.UseSerilogRequestLogging();
            app.MapPrometheusScrapingEndpoint(); // Отдаёт все метрики по GET /metrics

            using (var scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<GatewayDbContext>();
                await db.Database.MigrateAsync();
            }

            app.MapPost("/classify", async (ClassifyRequest req,
                                            [FromHeader(Name = "Idempotency-Key")] string? clientKey,
                                            GatewayDbContext dbContext,
                                            CancellationToken ct) =>
            {
                if (string.IsNullOrWhiteSpace(req.Text))
                    return Results.BadRequest("Текст не может быть пустым");

                var normalizedKey = string.IsNullOrWhiteSpace(clientKey) ? null : clientKey.Trim();
                if (normalizedKey is { Length: > 128 })
                    return Results.BadRequest("Idempotency-Key не должен превышать 128 символов");

                // 1. Проверка последовательного дубля до записи в БД
                if (normalizedKey is not null)
                {
                    var existing = await dbContext.IntakeRequests
                        .AsNoTracking()
                        .FirstOrDefaultAsync(x => x.IdempotencyKey == normalizedKey, ct);

                    if (existing is not null)
                    {
                        return Results.Ok(new
                        {
                            IntakeId = existing.Id,
                            Status = existing.Status.ToString()
                        });
                    }
                }

                if (string.IsNullOrWhiteSpace(normalizedKey))
                    return Results.BadRequest("Idempotency-key не задан");

                var now = DateTime.UtcNow;
                var intakeId = Guid.CreateVersion7();
                var traceId = Activity.Current?.Id ?? string.Empty;

                var intakeRequest = new IntakeRequest(intakeId, req.Text, now, normalizedKey);
                var outboxEvent = new RawRequestReceivedEvent(intakeId, req.Text);

                var outboxMessage = new OutboxMessage(
                    id: Guid.CreateVersion7(),
                    type: nameof(RawRequestReceivedEvent),
                    payload: JsonSerializer.Serialize(outboxEvent),
                    createdAtUtc: now,
                    traceId: traceId,
                    idempotencyKey: intakeId);

                dbContext.IntakeRequests.Add(intakeRequest);
                dbContext.OutboxMessages.Add(outboxMessage);

                try
                {
                    await dbContext.SaveChangesAsync(ct);
                }
                catch (DbUpdateException ex) when (normalizedKey is not null
                    && ex.InnerException is Npgsql.PostgresException { SqlState: "23505" })
                {
                    // 2. Защита от race condition при одновременных дублях
                    var existing = await dbContext.IntakeRequests
                        .AsNoTracking()
                        .FirstAsync(x => x.IdempotencyKey == normalizedKey, ct);

                    return Results.Ok(new
                    {
                        IntakeId = existing.Id,
                        Status = existing.Status.ToString()
                    });
                }

                return Results.Accepted($"/intake/{intakeId}", new
                {
                    IntakeId = intakeId,
                    Status = intakeRequest.Status.ToString()
                });
            }).AllowAnonymous();

            app.MapPost("/classify/batch", async (PythonBatchRequest req,
                                                  [FromHeader(Name = "Idempotency-Key")] string? clientKey,
                                                  GatewayDbContext dbContext,
                                                  CancellationToken ct) =>
            {
                if (req.Texts is null || req.Texts.Count == 0)
                    return Results.BadRequest("Список текстов пуст");

                var normalizedKey = string.IsNullOrWhiteSpace(clientKey) ? null : clientKey.Trim();
                if (normalizedKey is { Length: > 100 }) // оставляем запас под ":9999" (итого <= 128)
                    return Results.BadRequest("Idempotency-Key не должен превышать 100 символов");

                // 1. Проверяем, не приходил ли уже этот батч (ищем все записи с префиксом "{normalizedKey}:")
                if (normalizedKey is not null)
                {
                    var prefix = $"{normalizedKey}:";
                    var existingBatch = await dbContext.IntakeRequests
                        .AsNoTracking()
                        .Where(x => x.IdempotencyKey != null && x.IdempotencyKey.StartsWith(prefix))
                        .OrderBy(x => x.Id) // Guid v7 сортируется строго в порядке создания!
                        .ToListAsync(ct);

                    if (existingBatch.Count > 0)
                    {
                        return Results.Ok(existingBatch.Select(x => new
                        {
                            IntakeId = x.Id,
                            Status = x.Status.ToString()
                        }));
                    }
                }

                var now = DateTime.UtcNow;
                var traceId = Activity.Current?.Id ?? string.Empty;
                var createdIds = new List<Guid>(req.Texts.Count);

                var index = 0;
                foreach (var text in req.Texts.Where(t => !string.IsNullOrWhiteSpace(t)))
                {
                    var intakeId = Guid.CreateVersion7();
                    createdIds.Add(intakeId);

                    var itemKey = normalizedKey is null ? null : $"{normalizedKey}:{index}";
                    index++;

                    dbContext.IntakeRequests.Add(new IntakeRequest(intakeId, text, now, itemKey));
                    dbContext.OutboxMessages.Add(new OutboxMessage(
                        id: Guid.CreateVersion7(),
                        type: nameof(RawRequestReceivedEvent),
                        payload: JsonSerializer.Serialize(new RawRequestReceivedEvent(intakeId, text)),
                        createdAtUtc: now,
                        traceId: traceId,
                        idempotencyKey: intakeId));
                }

                try
                {
                    await dbContext.SaveChangesAsync(ct);
                }
                catch (DbUpdateException ex) when (normalizedKey is not null
                    && ex.InnerException is Npgsql.PostgresException { SqlState: "23505" })
                {
                    var existing = await dbContext.IntakeRequests
                        .AsNoTracking()
                        .FirstAsync(x => x.IdempotencyKey == normalizedKey, ct);

                    return Results.Ok(new
                    {
                        IntakeId = existing.Id,
                        Status = existing.Status.ToString()
                    });
                }

                return Results.Accepted(value: new
                {
                    TotalAccepted = createdIds.Count,
                    Status = nameof(IntakeStatus.PendingClassification),
                    IntakeIds = createdIds
                });
            }).AllowAnonymous();

            // 3. Проверка статуса конкретной заявки (поллинг клиентом после 202 Accepted)
            app.MapGet("/intake/{id:guid}", async (
                Guid id,
                GatewayDbContext dbContext,
                CancellationToken ct) =>
            {
                var intake = await dbContext.IntakeRequests
                    .AsNoTracking()
                    .FirstOrDefaultAsync(x => x.Id == id, ct);

                if (intake is null)
                    return Results.NotFound();

                return Results.Ok(new IntakeStatusResponse
                (
                    intake.Id,
                    intake.Status.ToString(),
                    intake.Category,
                    intake.Confidence,
                    intake.OrderId,
                    intake.Error
                ));
            })
                .AllowAnonymous();

            // for load testing
            app.MapPost("/intake/sync", async (
                ClassifyRequest req,
                IIntakeService intakeService,
                CancellationToken ct) =>
            {
                var result = await intakeService.ProcessSingleAsync(Guid.CreateVersion7(), req.Text, ct);
                return Results.Ok(result);
            });

            // 1. Очередь заявок на ручную проверку (или фильтр по любому статусу)
            app.MapGet("/intake", async (
                IntakeStatus? status,
                int? limit,
                GatewayDbContext dbContext,
                CancellationToken ct) =>
            {
                var query = dbContext.IntakeRequests.AsNoTracking();

                if (status is not null)
                    query = query.Where(x => x.Status == status);

                var items = await query
                    .OrderBy(x => x.CreatedAtUtc)
                    .Take(Math.Clamp(limit ?? 50, 1, 200))
                    .Select(x => new IntakeStatusResponse
                    (
                        x.Id,
                        x.Status.ToString(),
                        x.Category,
                        x.Confidence,
                        x.OrderId,
                        x.Error
                    ))
                    .ToListAsync(ct);

                return Results.Ok(items);
            }).RequireAuthorization("ManagerOnly");

            // 2. Решение оператора по заявке в статусе ManualReview
            app.MapPost("/intake/{id:guid}/resolve", async (
                Guid id,
                ResolveIntakeRequest req,
                GatewayDbContext dbContext,
                GatewayMetrics metrics,
                CancellationToken ct) =>
            {
                var intake = await dbContext.IntakeRequests.FirstOrDefaultAsync(x => x.Id == id, ct);
                if (intake is null)
                    return Results.NotFound();

                // Защита от двойного клика / параллельной обработки двумя операторами
                if (intake.Status != IntakeStatus.ManualReview)
                    return Results.Conflict($"Заявка уже обработана (текущий статус: {intake.Status}).");

                metrics.RecordManualReviewResolved(req.Approve);

                if (!req.Approve)
                {
                    intake.RejectManually();
                    await dbContext.SaveChangesAsync(ct);
                    return Results.Ok(new { intake.Id, Status = intake.Status.ToString() });
                }

                var finalCategory = string.IsNullOrWhiteSpace(req.Category)
                    ? (intake.Category ?? "Задача")
                    : req.Category;

                intake.ApproveManually(finalCategory);

                var outboxMessage = new OutboxMessage(
                    id: Guid.CreateVersion7(),
                    type: nameof(ManualReviewApprovedEvent),
                    payload: JsonSerializer.Serialize(new ManualReviewApprovedEvent(intake.Id, intake.Text, finalCategory)),
                    createdAtUtc: DateTime.UtcNow,
                    traceId: Activity.Current?.Id ?? string.Empty,
                    idempotencyKey: intake.Id);

                dbContext.OutboxMessages.Add(outboxMessage);
                await dbContext.SaveChangesAsync(ct);

                return Results.Accepted($"/intake/{intake.Id}", new
                {
                    IntakeId = intake.Id,
                    Status = intake.Status.ToString(),
                    Category = finalCategory
                });
            }).RequireAuthorization("ManagerOnly");

            app.MapDelete("/admin/idempotency/expired", async (
                GatewayDbContext db,
                int olderThanHours = 24,
                CancellationToken ct = default) =>
            {
                var cutoff = DateTime.UtcNow.AddHours(-olderThanHours);

                var cleanedCount = await db.IntakeRequests
                    .Where(x => x.IdempotencyKey != null
                                && x.CreatedAtUtc < cutoff
                                && x.Status != IntakeStatus.PendingClassification)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.IdempotencyKey, (string?)null), ct);

                return Results.Ok(new
                {
                    CleanedCount = cleanedCount,
                    CutoffUtc = cutoff
                });
            })
                .RequireAuthorization("SystemCleanupOnly");

            // Configure the HTTP request pipeline.
            if (app.Environment.IsDevelopment())
            {
            }

            app.MapOpenApi();
            app.MapScalarApiReference();

            app.UseHttpsRedirection();

            app.UseAuthorization();


            app.MapControllers();

            app.Run();
        }
    }
}

public partial class Program { }