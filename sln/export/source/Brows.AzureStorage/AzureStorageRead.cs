using Azure;
using System;
using System.IO;
using System.Net.Http.Headers;
using System.Threading.Tasks;

namespace Brows;

internal sealed class AzureStorageRead : Stream {
    private readonly Stream Inner;
    private readonly Response Response;

    internal Stream Content => this;
    internal long TotalLength { get; }

    internal AzureStorageRead(Stream inner, Response response, long length) {
        Inner = inner ?? throw new ArgumentNullException(nameof(inner));
        Response = response ?? throw new ArgumentNullException(nameof(response));
        Length = length;
        TotalLength =
            response.Headers.TryGetValue("Content-Range", out var header) &&
            ContentRangeHeaderValue.TryParse(header, out var range)
                ? (range.Length ?? length)
                : (length);
    }

    protected override void Dispose(bool disposing) {
        if (disposing) {
            try {
                Inner.Dispose();
            }
            finally {
                Response.Dispose();
            }
        }
        base.Dispose(disposing);
    }

    public override bool CanRead => Inner.CanRead;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length { get; }
    public override long Position {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count) {
        try {
            return Inner.Read(buffer, offset, count);
        }
        catch (Exception ex) {
            throw AzureStorageException.From(ex, "Read");
        }
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken token) {
        return ReadAsync(buffer.AsMemory(offset, count), token).AsTask();
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default) {
        try {
            return await Inner.ReadAsync(buffer, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) {
            throw new OperationCanceledException(token);
        }
        catch (Exception ex) {
            throw AzureStorageException.From(ex, "Read");
        }
    }

    public override void Flush() {
        throw new NotSupportedException();
    }

    public override long Seek(long offset, SeekOrigin origin) {
        throw new NotSupportedException();
    }

    public override void SetLength(long value) {
        throw new NotSupportedException();
    }

    public override void Write(byte[] buffer, int offset, int count) {
        throw new NotSupportedException();
    }
}
