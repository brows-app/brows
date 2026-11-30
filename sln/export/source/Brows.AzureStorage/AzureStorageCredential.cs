using Azure;
using Azure.Storage;
using Azure.Storage.Blobs;
using Azure.Storage.Files.Shares;
using System;
using System.Data.Common;
using System.Linq;

namespace Brows;

internal sealed class AzureStorageCredential {
    private AzureStorageCredential(StorageSharedKeyCredential sharedKey) {
        SharedKey = sharedKey ?? throw new ArgumentNullException(nameof(sharedKey));
    }

    internal AzureSasCredential Sas { get; }
    internal StorageSharedKeyCredential SharedKey { get; }

    internal AzureStorageCredential(string token) {
        Sas = new AzureSasCredential(token);
    }

    internal static AzureStorageCredential FromAccountKey(AzureStorageLocation location, string input) {
        var inputIsInvalid = string.IsNullOrEmpty(input) || input.Any(char.IsWhiteSpace);
        if (inputIsInvalid) {
            return null;
        }
        try {
            if (Convert.FromBase64String(input).Length == 0) {
                return null;
            }
            return new AzureStorageCredential(new StorageSharedKeyCredential(location.Account, input));
        }
        catch (FormatException) {
            return null;
        }
    }

    internal static AzureStorageCredential FromConnectionString(AzureStorageLocation location, string input) {
        var inputIsInvalid = string.IsNullOrWhiteSpace(input) || input.Any(char.IsControl);
        if (inputIsInvalid) {
            return null;
        }
        try {
            var settings = new DbConnectionStringBuilder { ConnectionString = input };
            var hasAccountKey =
                settings.TryGetValue("AccountName", out var account) &&
                settings.TryGetValue("AccountKey", out _);
            if (!hasAccountKey) {
                return null;
            }
            var accountsMatch = string.Equals(account.ToString(), location.Account, StringComparison.Ordinal);
            if (!accountsMatch) {
                return null;
            }
            var blobEndpoint = new BlobServiceClient(input).Uri;
            var fileEndpoint = new ShareServiceClient(input).Uri;
            var endpointsMatch =
                blobEndpoint.AbsoluteUri == $"https://{location.Account}.blob.core.windows.net/" &&
                fileEndpoint.AbsoluteUri == $"https://{location.Account}.file.core.windows.net/";
            if (!endpointsMatch) {
                return null;
            }
            var key = settings["AccountKey"].ToString();
            var keyStringLength = Convert.FromBase64String(key).Length;
            if (keyStringLength == 0) {
                return null;
            }
            return new AzureStorageCredential(new StorageSharedKeyCredential(
                accountName: location.Account,
                accountKey: key));
        }
        catch (ArgumentException) {
            return null;
        }
        catch (FormatException) {
            return null;
        }
    }
}
