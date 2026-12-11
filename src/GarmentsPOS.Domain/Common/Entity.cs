namespace GarmentsPOS.Domain.Common;

/// <summary>Base type for entities with an integer identity key.</summary>
public abstract class Entity
{
    public int Id { get; set; }
}
