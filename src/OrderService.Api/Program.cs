
using FluentValidation;
using FluentValidation.AspNetCore;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using OrderService.Application;
using OrderService.Infrastructure;
using OrderService.Infrastructure.BackgroundJobs;
using OrderService.Infrastructure.Consumers;
using Serilog;
using WebApplication3.Validators;

namespace WebApplication3
{
    public class Program
    {
        public static async Task Main(string[] args)
        {
            var builder = WebApplication.CreateBuilder(args);

            builder.Services.AddOpenTelemetry()
                .ConfigureResource(resource => resource.AddService("OrderService.Api"))
                .WithTracing(tracing =>
                {
                    tracing
                    .SetSampler(new AlwaysOnSampler())
                    .AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddEntityFrameworkCoreInstrumentation()
                    .AddSource("MassTransit")
                    .AddSource("OutboxWorker")
                    .AddOtlpExporter();
                })
                .WithMetrics(metrics =>
                {
                    metrics
                    .AddAspNetCoreInstrumentation()
                    .AddRuntimeInstrumentation()
                    .AddMeter("MassTransit")
                    .AddOtlpExporter();
                });

            builder.Services.AddControllers();

            builder.Services.AddMediatR(cfg => cfg.RegisterServicesFromAssemblyContaining(typeof(CreateOrderHandler)));

            builder.Services.AddDbContext<AppDbContext>(opts =>
                opts.UseNpgsql(builder.Configuration.GetConnectionString("DefaultConnection")));
            builder.Services.AddMassTransit(opts =>
            {
                opts.AddConsumer<OrderCreatedConsumer>();
                opts.SetKebabCaseEndpointNameFormatter();
                var rabbitMqConnectionString = builder.Configuration.GetConnectionString("RabbitMq")
                    ?? throw new InvalidOperationException("Строка подключения RabbitMq не найдена");

                opts.UsingRabbitMq((context, cfg) =>
                {
                    cfg.Host(rabbitMqConnectionString);
                    /*cfg.Host("orders-rabbitmq", "/", h =>
                    {
                        h.Username("guest");
                        h.Password("guest");
                    });*/

                    cfg.ConfigureEndpoints(context);
                });
            });

            builder.Services.AddHostedService<OutboxProcessorJob>();
            builder.Services.AddScoped<IIdempotencyService, IdempotencyService>();
            // Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
            builder.Services.AddOpenApi();

            builder.Services.AddValidatorsFromAssemblyContaining(typeof(CreateOrderRequestValidator));
            builder.Services.AddFluentValidationAutoValidation();

            builder.Host.UseSerilog((context, services, configuration) =>
            {
                configuration.ReadFrom.Configuration(context.Configuration);
            });

            var app = builder.Build();

            app.UseSerilogRequestLogging();

            using (var scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                await db.Database.MigrateAsync();
            }

            // Configure the HTTP request pipeline.
            if (app.Environment.IsDevelopment())
            {
                app.MapOpenApi();
            }

            app.UseHttpsRedirection();

            app.UseAuthorization();


            app.MapControllers();

            await app.RunAsync();
        }
    }
}

public partial class Program { }