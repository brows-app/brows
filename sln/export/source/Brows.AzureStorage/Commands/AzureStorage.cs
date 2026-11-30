using Domore.Conf.Cli;

namespace Brows.Commands;

internal sealed class AzureStorage : Command<AzureStorage.Parameter> {
    protected sealed override bool Work(Context context) {
        if (context is null) {
            return false;
        }
        if (!context.HasParameter(out var parameter)) {
            return false;
        }
        var kind = parameter.Kind switch {
            Kind.Blob => "blob",
            Kind.File => "file",
            _ => null
        };
        if (kind is null) {
            return false;
        }
        var act = parameter.Account?.Trim() ?? "";
        var url = act == "" ? null : $"https://{act}.{kind}.core.windows.net/";
        if (url is null) {
            return false;
        }
        var parsed = AzureStorageLocation.TryParse(url, out var location);
        if (!parsed) {
            return false;
        }
        return context.Operate((progress, token) =>
            context.Provide(location.Id, parameter.Where, token));
    }

    public enum Kind {
        Blob,
        File,
    }

    public sealed class Parameter {
        [CliArgument]
        [CliRequired]
        public string Account { get; set; }

        public Kind Kind { get; set; }
        public CommandContextProvide Where { get; set; } = CommandContextProvide.ActivePanel;
    }
}
