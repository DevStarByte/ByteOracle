namespace ByteOracle.Domain.Objects;

/// <summary>Discriminator for the shared <see cref="IntelObject"/> base table.</summary>
public enum ObjectKind
{
    Dossier = 1,
    Entity = 2,
    File = 3,
}
