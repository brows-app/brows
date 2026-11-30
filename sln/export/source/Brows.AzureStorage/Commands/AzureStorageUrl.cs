namespace Brows.Commands;

internal sealed class AzureStorageUrl : Command {
    protected sealed override bool ArbitraryWork(ICommandContext context) {
        if (context is null) {
            return false;
        }
        if (!context.HasInput(out var input)) {
            return false;
        }
        if (!AzureStorageLocation.TryParse(input, out var location)) {
            return false;
        }
        return context.Operate((progress, token) =>
            context.Provide(location.Id, CommandContextProvide.ActivePanel, token));
    }
}
