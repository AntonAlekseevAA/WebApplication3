namespace OrderService.Infrastructure
{
    public static class MessageTypeResolver
    {
        private static readonly Lazy<IReadOnlyDictionary<string, Type>> _types =
            new(() => AppDomain.CurrentDomain.GetAssemblies()
                .Where(a => !a.IsDynamic)
                .SelectMany(a => a.GetTypes())
                .Where(t => t is { IsClass: true, IsAbstract: false } &&
                            typeof(object).IsAssignableFrom(t)) // сузьте до ваших контрактов, если возможно
                .GroupBy(t => t.Name)
                .ToDictionary(g => g.Key, g => g.First()));

        public static Type Resolve(string typeName) =>
            _types.Value.TryGetValue(typeName, out var type)
                ? type
                : throw new InvalidOperationException($"Тип сообщения не найден: {typeName}");
    }
}