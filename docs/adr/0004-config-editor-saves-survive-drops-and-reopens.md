# Config editor saves survive drops and reopens

The application-row config editor auto-saves its dirty text before anything
destroys the mounted editor: closing the Config tab (awaited; a rejected save
keeps the tab open), closing the panel or switching rows (awaited through a
queued toggle so rapid clicks stay ordered), pressing Generate or changing the
state dropdown (awaited; on rejection the state reload is skipped), and
render-driven rebuilds like search, filter chips, and Refresh (fire-and-forget,
silent — blocking the list on a bad config would leave it unusable). Every save
is tracked per application key and takeover waits for in-flight saves for its
key before fetching, so a reopen mounts post-save content even when the save
raced it — the server validates before writing, so the write is the request's
last step. File responses send Cache-Control: no-store for the same reason. A
rejected save never drops the editor, since its dirty text then exists nowhere
else.
