namespace HemoCluster.Application.Storage;

public sealed class StorageUnavailableException(Exception cause)
    : Exception("The image storage cannot be reached right now. Try again in a moment.", cause);
