# Azure Storage

Use `azure-storage acctdemo` to open a Blob storage account, or `azure-storage acctdemo kind=file` to open Azure Files. The `account` property can also be supplied by name.

Enter `https://acctdemo.blob.core.windows.net/` in the command palette to list containers or `https://acctdemo.file.core.windows.net/` to list shares. Azure HTTPS URLs open directly in the active panel, including URLs stored in bookmarks. Paste a SAS, an account-key connection string, or a bare Base64 account key in the masked prompt; its kind is detected automatically. A bare key uses the account name from the storage URL. For an account SAS select the relevant service (`ss=b` or `ss=f`), service, container and object resource types (`srt=sco`), read and list permissions (`sp=rl`), and HTTPS (`spr=https`).

With a share or container SAS, start inside its scope, for example `https://acctdemo.blob.core.windows.net/logs/2026/`. Grant read and list permissions. Accounts that disable Shared Key require a Blob user-delegation SAS. Azure Files browsing requires Shared Key support.

Enter opens a folder or downloads a read-only temporary copy marked as Internet content. Alt+P toggles preview. Refresh retries the listing and requests a replacement credential after access is denied. Credentials are saved in Brows secret data, protected by the secret-data password. Each listing is limited to 10,000 entries by default.

Use `copy next` (or `c n`) to copy selected files or blobs to the next panel, such as a file-system directory. Files are streamed in full with their displayed names. Folders, containers and shares are not copied recursively.

Connection strings must match the account in the location and use HTTPS public Azure endpoints (`core.windows.net`). Saved credentials are restored by endpoint and container or share scope; in-memory credentials are reused for later navigation. After access is denied, refresh asks again and accepts either kind for the replacement too.
