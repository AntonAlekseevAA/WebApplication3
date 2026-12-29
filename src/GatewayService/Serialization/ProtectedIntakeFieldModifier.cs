using System.Text.Json.Serialization.Metadata;

namespace GatewayService.Serialization
{
    public static class ProtectedIntakeFieldModifier
    {
        public static Action<JsonTypeInfo> CreateModifier(IHttpContextAccessor httpContextAccessor)
        {
            return typeInfo =>
            {
                if (typeInfo.Kind != JsonTypeInfoKind.Object)
                    return;

                foreach (var property in typeInfo.Properties)
                {
                    var isProtected = property.AttributeProvider?
                        .GetCustomAttributes(typeof(ProtectedIntakeFieldAttribute), inherit: true)
                        .Length > 0;

                    if (!isProtected)
                        continue;

                    // Свойство сериализуется в JSON ТОЛЬКО для ролей Manager или User
                    property.ShouldSerialize = (_, _) =>
                    {
                        var user = httpContextAccessor.HttpContext?.User;
                        return user?.Identity?.IsAuthenticated == true
                               && (user.IsInRole("Manager") || user.IsInRole("User"));
                    };
                }
            };
        }
    }
}