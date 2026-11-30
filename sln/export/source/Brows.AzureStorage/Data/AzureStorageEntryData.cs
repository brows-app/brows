using Brows.Exports;
using System;
using System.Threading.Tasks;

namespace Brows.Data;

internal static class AzureStorageEntryData {
    public sealed class Icon : EntryDataExport<AzureStorageEntry, object> {
        [ImportOptional]
        internal IAzureStorageEntryIcon Service { get; set; }

        protected sealed override async Task<object> GetValue(AzureStorageEntry entry,
                                                              Action<object> progress,
                                                              CancellationToken token) {
            if (entry is null) {
                return null;
            }
            var icon = default(object);
            var task = Service?.Work(directory: !entry.Leaf,
                                     extension: entry.Extension,
                                     set: value => icon = value,
                                     token);
            var unavailable = task is null || !await task;
            if (unavailable) {
                return null;
            }
            return icon;
        }

        public sealed override string Group => nameof(AzureStorageEntryData);
    }

    public sealed class Name : Definition<string> {
        public Name() : base(entry => entry.Name) {
            Width = 250;
        }
    }

    public sealed class Kind : Definition<AzureStorageKind>, IEntryDataConverter {
        [ImportOptional]
        internal ITranslationExport Translation { get; set; }

        public Kind() : base(entry => entry.Item.Kind) {
            Converter = this;
        }

        string IEntryDataConverter.Convert(object value, object parameter, CultureInfo culture) {
            return Translation?.Value("AzureStorage_Kind_" + value) ?? value?.ToString();
        }
    }

    public sealed class Length : Definition<long?> {
        public Length() : base(entry => entry.Item.Length) {
            Width = 100;
            Converter = EntryDataConverter.FileSystemSize;
            Alignment = EntryDataAlignment.Right;
        }
    }

    public sealed class Modified : Definition<DateTimeOffset?> {
        public Modified() : base(entry => entry.Item.Modified) {
            Width = 175;
        }
    }

    internal abstract class Definition<T> : EntryDataExport<AzureStorageEntry, T> {
        private Func<AzureStorageEntry, T> Value { get; }

        protected Definition(Func<AzureStorageEntry, T> value) {
            Value = value ?? throw new ArgumentNullException(nameof(value));
        }

        protected sealed override Task<T> GetValue(AzureStorageEntry entry,
                                                   Action<T> progress,
                                                   CancellationToken token) {
            ArgumentNullException.ThrowIfNull(entry);
            return Task.FromResult(Value(entry));
        }

        public sealed override string Group => nameof(AzureStorageEntryData);
    }
}
