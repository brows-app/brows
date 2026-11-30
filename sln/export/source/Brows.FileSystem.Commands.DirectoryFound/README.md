# Directory suggestions

The palette searches directory names after four characters of plain text. Searches run on a worker,
one at a time, with a bounded queue. Each search returns at most 128 suggestions by default. Both fresh
and cached results yield between batches so the UI can process keyboard input.

Canceled searches check cancellation before advancing through every directory, including non-matches.
An operating-system directory read already in progress may still finish, but the palette does not wait
for it when canceling the search.

Override these defaults in `brows.config/commands.conf` beside the executable:

```conf
DirectoryFound.InputLengthTrigger = 4
DirectoryFound.SuggestionMax = 128
DirectoryFound.CacheDuration = 00:00:10
```

`Ctrl+Alt+L` opens the palette with directory discovery excluded for that palette session.
