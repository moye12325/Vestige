namespace Vestige.Library;

internal readonly record struct ReviewMode(bool IncludeRaw = false)
{
    public bool Supports(string extension) =>
        ImageFormats.Supports(extension) || (IncludeRaw && RawFormats.Supports(extension));
}
