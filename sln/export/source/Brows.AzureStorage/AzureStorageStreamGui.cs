using System;

namespace Brows;

internal sealed class AzureStorageStreamGui : EntryStreamGui {
    private EntryStreamGuiOptions PreviewOptions => Entry.Provider.StreamOptions;

    private long? PreviewReadLimit {
        get {
            var options = PreviewOptions;
            if (ForceMarkdown) {
                var markdownLimit = options.Markdown.SourceLengthMax;
                if (markdownLimit == long.MaxValue) {
                    return null;
                }
                /*
                 * Let the Markdown decoder read one extra byte to detect overflow.
                 */
                return markdownLimit is >= 0 ? markdownLimit + 1 : markdownLimit;
            }
            var useTextLimit = ForceText && !ForceImage;
            if (useTextLimit) {
                return options.Text.SourceLengthMax;
            }
            if (ForceImage) {
                return options.Image.SourceLengthMax;
            }
            var textLimit = options.Text.SourceLengthMax;
            var imageLimit = options.Image.SourceLengthMax;
            var hasUnlimitedPreview = !textLimit.HasValue || !imageLimit.HasValue;
            if (hasUnlimitedPreview) {
                return null;
            }
            return Math.Max(textLimit.Value, imageLimit.Value);
        }
    }

    public sealed override IEntryStreamSource Source =>
        new AzureStoragePreviewStreamSource(Entry, PreviewReadLimit);

    public sealed override IEntryStreamGuiOptions Options =>
        Entry.Provider.StreamOptions;

    public sealed override bool ForceMarkdown =>
        Entry.Leaf &&
        PreviewOptions.Markdown.Extensions.Contains(Entry.Extension);

    public sealed override bool ForceText =>
        Entry.Leaf &&
        PreviewOptions.Text.Extensions.Contains(Entry.Extension) &&
        !PreviewOptions.Image.Extensions.Contains(Entry.Extension);

    public sealed override bool ForceImage =>
        Entry.Leaf &&
        PreviewOptions.Image.Extensions.Contains(Entry.Extension);

    public AzureStorageEntry Entry { get; }

    public AzureStorageStreamGui(AzureStorageEntry entry) {
        Entry = entry ?? throw new ArgumentNullException(nameof(entry));
    }
}
