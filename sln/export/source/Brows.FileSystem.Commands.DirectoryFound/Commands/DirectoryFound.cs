using Domore.Logs;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

namespace Brows.Commands;

internal sealed class DirectoryFound : Command {
    private static readonly ILog Log = Logging.For(typeof(DirectoryFound));

    private readonly Option Opt = new();
    private readonly ConcurrentDictionary<string, DirectoryCache> Cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly DirectorySearch Search = new();

    private ICommandSuggestion Suggestion(ICommandContext context, DirectoryItem item) {
        return Suggestion(
            context: context,
            description: item.Path,
            group: nameof(DirectoryFound),
            groupOrder: Opt.SuggestionGroupOrder,
            help: item.Name,
            input: item.Path,
            relevance: context.HasInput(out var input)
                ? item.Name.Length - input.Length
                : null);
    }

    protected sealed override CommandConfig Config => Opt;

    protected sealed override async
    IAsyncEnumerable<ICommandSuggestion> Suggest(ICommandContext context,
                                                 [EnumeratorCancellation] CancellationToken token) {
        if (context is null) {
            yield break;
        }
        if (context.DidTrigger(out _)) {
            yield break;
        }
        if (!context.HasInput(out var input)) {
            yield break;
        }
        var mightBeEnvVar = input.Length > 0 && input[0] == '%';
        if (mightBeEnvVar) {
            var inp = input.Length > 2 && input.EndsWith('%')
                ? input.Substring(1, input.Length - 2)
                : input.Length > 1
                    ? input.Substring(1)
                    : "";
            var envVars = await DirectoryX.EnvironmentVariablePaths(token);
            foreach (var envVar in envVars) {
                if (token.IsCancellationRequested) {
                    token.ThrowIfCancellationRequested();
                }
                var name = envVar.Key;
                var suggest = name.StartsWith(inp, StringComparison.OrdinalIgnoreCase);
                if (suggest) {
                    yield return Suggestion(context, new DirectoryItem { Name = name, Path = envVar.Value });
                }
            }
            yield break;
        }
        var lengthIsSufficient = input.Length >= Opt.InputLengthTrigger;
        if (lengthIsSufficient == false) {
            yield break;
        }
        var isInvalid = DirectoryX.Invalid(input);
        if (isInvalid) {
            yield break;
        }
        var mightBePath = DirectoryX.Separated(input);
        if (mightBePath) {
            yield break;
        }
        if (Cache.TryGetValue(input, out var cache)) {
            var cacheAge = cache.Age;
            var cacheExpired = cacheAge > Opt.CacheDuration;
            if (Log.Info()) {
                Log.Info(Log.Join(nameof(input), input, nameof(cache), cacheAge, nameof(cacheExpired), cacheExpired));
            }
            if (cacheExpired == false) {
                var count = 0;
                foreach (var item in cache.Items) {
                    if (token.IsCancellationRequested) {
                        token.ThrowIfCancellationRequested();
                    }
                    if (count == 16) {
                        await Task.Delay(1, token);
                        count = 0;
                    }
                    yield return Suggestion(context, item);
                    count++;
                }
                yield break;
            }
        }
        var items = new List<DirectoryItem>();
        var directories = Search.Read(input, Math.Max(1, Opt.SuggestionMax), token);
        await foreach (var directory in directories) {
            var item = DirectoryItem.From(directory);
            items.Add(item);
            yield return Suggestion(context, item);
        }
        token.ThrowIfCancellationRequested();
        if (Cache.Count >= 64) {
            Cache.Clear();
        }
        Cache[input] = new(input, items);
    }

    private sealed class Option : CommandConfig {
        public int InputLengthTrigger { get; set; } = 4;
        public int SuggestionMax { get; set; } = 128;
        public int SuggestionGroupOrder { get; set; } = 1000;
        public TimeSpan CacheDuration { get; set; } = TimeSpan.FromSeconds(10);
    }

    private sealed class DirectoryItem {
        public string Path { get; init; }
        public string Name { get; init; }

        public static DirectoryItem From(DirectoryInfo info) {
            ArgumentNullException.ThrowIfNull(info);
            return new DirectoryItem {
                Path = info.FullName,
                Name = info.Name
            };
        }
    }

    private sealed class DirectoryCache {
        public TimeSpan Age => DateTime.UtcNow - Birth;

        public string Key { get; }
        public DateTime Birth { get; }
        public IEnumerable<DirectoryItem> Items { get; }

        public DirectoryCache(string key, IEnumerable<DirectoryItem> items) {
            Key = key;
            Birth = DateTime.UtcNow;
            Items = new List<DirectoryItem>(items);
        }
    }
}
