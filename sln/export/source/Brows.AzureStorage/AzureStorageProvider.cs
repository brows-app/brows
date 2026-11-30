using Brows.Panels.PanelSecrets;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

namespace Brows;

internal sealed class AzureStorageProvider : Provider<AzureStorageEntry, AzureStorageConfig> {
    private long Generation;
    private readonly SemaphoreSlim Gate = new(1, 1);
    private readonly AzureStorageProviderFactory Factory;

    private string Text(string key, string fallback) {
        return Factory.Translation?.Value("AzureStorage_Status_" + key) ?? fallback;
    }

    private string Failure(Exception ex, AzureStorageCredential credential) {
        if (ex is AzureStorageException { Kind: "Denied" }) {
            Factory.Session.Invalidate(Location, credential);
            return Text("Denied", "Access denied");
        }
        return ex switch {
            AzureStorageException { Kind: "NotFound" } => Text("NotFound", "Location not found"),
            AzureStorageException { Kind: "Throttled" } => Text("Throttled", "Service busy"),
            AzureStorageException { Kind: "Archived" } => Text("Archived", "Archived"),
            InvalidDataException => Text("Malformed", "Malformed listing"),
            _ => Text("Transport", "Storage request failed")
        };
    }

    private async Task Load(bool initial, CancellationToken cancellation) {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellation, Token);
        var token = lifetime.Token;
        await Gate.WaitAsync(token);
        AzureStorageCredential credential = null;
        var received = false;
        try {
            token.ThrowIfCancellationRequested();
            Interlocked.Increment(ref Generation);
            Status = Text("Loading", "Loading");
            credential = Factory.Session.Find(Location);
            if (credential is null) {
                var secret = await GetSecret<ISecretPassword>(
                    key: Location.BaseId + Location.Resource,
                    promptFormat: "AzureStorage_Prompt_Secret",
                    promptArgs: [Address],
                    token: token);
                using var password = secret?.Password;
                token.ThrowIfCancellationRequested();
                if (password is not null) {
                    credential = Factory.Session.Store(Location, new NetworkCredential("", password).Password);
                }
                if (credential is null) {
                    Status = password is null
                        ? Text("CredentialRequired", "Credential required")
                        : Text("CredentialRejected", "The storage credential was not accepted.");
                    return;
                }
            }
            var items = new Dictionary<string, AzureStorageItem>(StringComparer.Ordinal);
            var markers = new HashSet<string>(StringComparer.Ordinal);
            string marker = null;
            var capped = false;
            var hasMorePages = false;
            do {
                var page = await Factory.Reader.List(Location, credential, marker, Math.Max(1, Config.PageSize), token);
                token.ThrowIfCancellationRequested();
                foreach (var item in page.Items) {
                    var listingLimitReached = items.Count >= Math.Max(1, Config.ListingEntryMax) &&
                        !items.ContainsKey(item.ID);
                    if (listingLimitReached) {
                        capped = true;
                        break;
                    }
                    items[item.ID] = item;
                }
                if (initial) {
                    await Apply(page.Items.Where(i => items.ContainsKey(i.ID)), token);
                    received |= items.Count > 0;
                }
                marker = page.Marker;
                capped |= marker is not null && items.Count >= Math.Max(1, Config.ListingEntryMax);
                var markerIsRepeated = marker is not null && !markers.Add(marker);
                if (markerIsRepeated) {
                    throw new InvalidDataException();
                }
                hasMorePages = !capped && marker is not null;
            } while (hasMorePages);
            token.ThrowIfCancellationRequested();
            if (!initial) {
                // Commit the completed snapshot even if the caller cancels during reconciliation.
                var commit = Token;
                await Revoke(Provided.Where(e => !items.ContainsKey(e.ID)).ToArray(), commit);
                await Apply(items.Values, commit);
            }
            if (capped) {
                var format = Text("Capped", "Showing the first {0} entries; more are available.");
                Status = string.Format(format, items.Count);
            }
            else {
                Status = items.Count == 0 ? Text("Empty", "Empty") : "";
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) {
            if (!Token.IsCancellationRequested) {
                Status = Text("Canceled", "Canceled");
            }
        }
        catch (Exception ex) {
            if (!Token.IsCancellationRequested) {
                Status = (received ? Text("Incomplete", "Incomplete:").TrimEnd() + " " : "") + Failure(ex, credential);
            }
        }
        finally {
            Gate.Release();
        }
    }

    private async Task Apply(IEnumerable<AzureStorageItem> items, CancellationToken token) {
        var additions = new List<AzureStorageEntry>();
        var updated = false;
        foreach (var group in items.GroupBy(item => item.ID, StringComparer.Ordinal)) {
            var item = group.Last();
            var entry = Lookup(id: item.ID);
            if (entry is null) {
                additions.Add(new(this, item));
            }
            else {
                updated |= await entry.Update(item, token);
            }
        }
        await Provide(additions, token);
        if (updated) {
            ((IEntryProvider)this).Observation.DataView.Sort(Sorting);
        }
    }

    internal ITranslation Translation => Factory.Translation;
    internal AzureStorageLocation Location { get; }
    internal CancellationToken LifetimeToken => Token;
    internal EntryStreamGuiOptions StreamOptions => Config.Stream;

    internal AzureStorageProvider(AzureStorageProviderFactory factory, AzureStorageLocation location)
        : base((location ?? throw new ArgumentNullException(nameof(location))).Id) {
        Factory = factory ?? throw new ArgumentNullException(nameof(factory));
        Location = location;
    }

    internal void OpenFailed() {
        Status = Text("OpenFailed", "Could not open the downloaded file.");
    }

    internal async Task<AzureStorageRead> Read(AzureStorageItem item, long? limit, CancellationToken token) {
        token.ThrowIfCancellationRequested();
        var generation = Volatile.Read(ref Generation);
        var credential = Factory.Session.Find(Location);
        var cannotRead = credential is null || item.Archived;
        if (cannotRead) {
            Status = item.Archived ? Text("Archived", "Archived") : Text("CredentialRequired", "Credential required");
            throw new IOException(Status);
        }
        try {
            return await Factory.Reader.Read(Location, credential, item, limit, token);
        }
        catch (Exception ex) when (!token.IsCancellationRequested) {
            var failure = Failure(ex, credential);
            var failureIsCurrent = generation == Volatile.Read(ref Generation) && !Token.IsCancellationRequested;
            if (failureIsCurrent) {
                Status = failure;
            }
            throw new IOException(failure);
        }
    }

    protected override Task Begin(CancellationToken token) {
        return Load(initial: true, token);
    }

    protected override Task Refresh(CancellationToken token) {
        return Load(initial: false, token);
    }

    public override string Parent => Location.Parent;
    public string Address => ID;
    public string Status { get => field; private set => Change(ref field, value); }
}
