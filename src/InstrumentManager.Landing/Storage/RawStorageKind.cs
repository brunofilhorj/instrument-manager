namespace InstrumentManager.Landing.Storage;

/// <summary>Onde o payload bruto fica: pasta local ou compartilhada, ou bucket S3.</summary>
public enum RawStorageKind
{
    Disk,
    S3,
}
