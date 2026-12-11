namespace GarmentsPOS.Domain.Administration;

/// <summary>The next number to issue for one document type in one business year. Numbers restart each year.</summary>
public sealed class DocumentSequence
{
    public int Id { get; set; }

    public DocumentType DocumentType { get; set; }

    public int Year { get; set; }

    public long NextNumber { get; set; }
}
