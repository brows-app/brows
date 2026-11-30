namespace Brows.Commands;

internal abstract class AzureStorageCommand<TParameter> : Command<TParameter> where TParameter : new() {
    protected sealed override Type Provider => typeof(AzureStorageProvider);
}
