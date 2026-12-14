# Storage

The blob-backed JSON document store that memories and scheduled errands are kept in. It registers nothing itself: `AddMemory()` and `AddErrands()` build their stores on it. Rules that span features are in `ARCHITECTURE.md` at the repo root.

- **BlobMemoryStore** / **BlobScheduledMessageStore** (`IMemoryStore`, `IScheduledMessageStore`) — Blob-backed persistence built on `BlobJsonDocumentStore<T>`.
- **BlobJsonDocumentStore\<T\>** (`IJsonDocumentStore<T>`) — Shared read-modify-write helper using ETag optimistic concurrency (`IfMatch`, or `IfNoneMatch: *` to create), retrying on 409/412, with an in-process semaphore to avoid self-conflict.
  **`MutateAsync` may invoke its callback more than once.** A lost write is retried against freshly loaded content, so a callback must reset any state it captures *at entry* — otherwise an abandoned attempt's outcome is reported as though it was committed. This caused two real bugs: a reminder reported as scheduled that did not exist, and an announced eviction that never happened. `BlobStoreRetryTests` pins both via a fake that replays the callback.

### Testing

Tests cover BlobMemoryStore/BlobScheduledMessageStore (mutation-retry correctness).
