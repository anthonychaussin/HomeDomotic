namespace HomeDomotic.Domain;

public readonly record struct DeviceName
{
    public string Value { get; }

    private DeviceName(string value) => Value = value;

    public static DeviceName Parse(string? value)
    {
        var name = value?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 80 || name.Any(char.IsControl))
            throw new ArgumentException("Le nom doit contenir entre 1 et 80 caractères lisibles.");
        return new DeviceName(name);
    }
}
