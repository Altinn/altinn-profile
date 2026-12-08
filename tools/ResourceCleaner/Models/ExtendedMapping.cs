namespace ResourceCleaner.Models;

public class ExtendedMapping
{
    public required string A2ServiceCode { get; set; }
    public required List<string> TargetResourceIds { get; set; }
}
