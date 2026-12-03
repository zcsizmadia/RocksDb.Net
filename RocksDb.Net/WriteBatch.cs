using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace RocksDbNet;

/// <summary>
/// An atomic write batch. Apply to the database with <see cref="RocksDb.Write(WriteBatch, WriteOptions)"/>.
/// Maps to <c>rocksdb_writebatch_t</c>.
/// </summary>
public sealed unsafe class WriteBatch : RocksDbHandle
{
    /// <summary>Creates an empty write batch.</summary>
    public WriteBatch()
        : base(NativeMethods.rocksdb_writebatch_create())
    {
    }

    /// <summary>Creates an empty write batch with per-key integrity protection.</summary>
    /// <param name="reservedBytes">Bytes to reserve up front, or 0.</param>
    /// <param name="protectionBytesPerKey">
    /// 8 to keep a checksum for every key and value in the batch, verified as
    /// the batch is applied, so memory corruption between building a batch and
    /// writing it is caught rather than persisted. 0, the default elsewhere,
    /// turns it off. RocksDb accepts no other value.
    /// </param>
    /// <remarks>
    /// The batch's maximum size is deliberately not offered. RocksDb enforces
    /// it by failing the write that would exceed it, and the C API discards
    /// that failure, so a capped batch would drop writes silently.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">An argument is out of range.</exception>
    public WriteBatch(int reservedBytes, int protectionBytesPerKey)
        : base(NativeMethods.rocksdb_writebatch_create_with_params(
            reserved_bytes: CheckReserved(reservedBytes),
            max_bytes: 0,
            protection_bytes_per_key: CheckProtection(protectionBytesPerKey),
            default_cf_ts_sz: 0))
    {
    }

    internal static nuint CheckReserved(int reservedBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(reservedBytes);
        return (nuint)reservedBytes;
    }

    // RocksDb asserts on any other value in a debug build and misbehaves in a
    // release one, so it is checked here rather than passed through.
    internal static nuint CheckProtection(int protectionBytesPerKey)
        => protectionBytesPerKey is 0 or 8
            ? (nuint)protectionBytesPerKey
            : throw new ArgumentOutOfRangeException(
                nameof(protectionBytesPerKey), protectionBytesPerKey, "Must be 0 or 8.");

    /// <summary>
    /// Wraps a batch RocksDb allocated, such as the one
    /// <see cref="WalIterator"/> produces for each WAL record.
    /// </summary>
    internal WriteBatch(nint handle)
        : base(handle)
    {
    }

    /// <summary>
    /// Wraps a batch owned by RocksDb, for the two batches handed to a
    /// <see cref="WalFilter"/> during recovery. With <paramref name="owned"/>
    /// <c>false</c> disposing this instance detaches from the pointer instead of
    /// destroying the batch.
    /// </summary>
    internal WriteBatch(nint handle, bool owned)
        : base(handle)
    {
        Owned = owned;
    }

    /// <summary>Returns the number of operations in the batch.</summary>
    public int Count => NativeMethods.rocksdb_writebatch_count(Handle);

    /// <summary>Clears all operations from the batch.</summary>
    public WriteBatch Clear()
    {
        NativeMethods.rocksdb_writebatch_clear(Handle);
        return this;
    }

    // ── Put ──────────────────────────────────────────────────────────────────

    /// <summary>Queues a Put into the default column family.</summary>
    public unsafe WriteBatch Put(ReadOnlySpan<byte> key, ReadOnlySpan<byte> value)
    {
        fixed (byte* k = key)
        fixed (byte* v = value)
            NativeMethods.rocksdb_writebatch_put(Handle, k, (nuint)key.Length, v, (nuint)value.Length);
        return this;
    }

    /// <summary>Queues a Put into the specified column family.</summary>
    public unsafe WriteBatch Put(ReadOnlySpan<byte> key, ReadOnlySpan<byte> value, ColumnFamilyHandle cf)
    {
        ArgumentNullException.ThrowIfNull(cf);
        fixed (byte* k = key)
        fixed (byte* v = value)
            NativeMethods.rocksdb_writebatch_put_cf(Handle, cf.Handle, k, (nuint)key.Length, v, (nuint)value.Length);
        return this;
    }

    /// <summary>Convenience overload using UTF-8 string key and value.</summary>
    public WriteBatch Put(string key, string value)
    {
        using var utf8 = PooledUtf8.Encode(key, value);
        return Put(utf8.First, utf8.Second);
    }

    /// <summary>Convenience overload using UTF-8 string key and value in a specific column family.</summary>
    public WriteBatch Put(string key, string value, ColumnFamilyHandle cf)
    {
        using var utf8 = PooledUtf8.Encode(key, value);
        return Put(utf8.First, utf8.Second, cf);
    }

    // ── Merge ────────────────────────────────────────────────────────────────

    /// <summary>Queues a Merge into the default column family.</summary>
    public unsafe WriteBatch Merge(ReadOnlySpan<byte> key, ReadOnlySpan<byte> value)
    {
        fixed (byte* k = key)
        fixed (byte* v = value)
            NativeMethods.rocksdb_writebatch_merge(Handle, k, (nuint)key.Length, v, (nuint)value.Length);
        return this;
    }

    /// <summary>Queues a Merge into the specified column family.</summary>
    public unsafe WriteBatch Merge(ReadOnlySpan<byte> key, ReadOnlySpan<byte> value, ColumnFamilyHandle cf)
    {
        ArgumentNullException.ThrowIfNull(cf);
        fixed (byte* k = key)
        fixed (byte* v = value)
            NativeMethods.rocksdb_writebatch_merge_cf(Handle, cf.Handle, k, (nuint)key.Length, v, (nuint)value.Length);
        return this;
    }

    // ── Delete ───────────────────────────────────────────────────────────────

    /// <summary>Queues a Delete from the default column family.</summary>
    public unsafe WriteBatch Delete(ReadOnlySpan<byte> key)
    {
        fixed (byte* k = key)
            NativeMethods.rocksdb_writebatch_delete(Handle, k, (nuint)key.Length);
        return this;
    }

    /// <summary>Queues a Delete from the specified column family.</summary>
    public unsafe WriteBatch Delete(ReadOnlySpan<byte> key, ColumnFamilyHandle cf)
    {
        ArgumentNullException.ThrowIfNull(cf);
        fixed (byte* k = key)
            NativeMethods.rocksdb_writebatch_delete_cf(Handle, cf.Handle, k, (nuint)key.Length);
        return this;
    }

    /// <summary>Convenience overload using a UTF-8 string key.</summary>
    public WriteBatch Delete(string key)
    {
        using var utf8 = PooledUtf8.Encode(key);
        return Delete(utf8.First);
    }

    /// <summary>Convenience overload using a UTF-8 string key in a column family.</summary>
    public WriteBatch Delete(string key, ColumnFamilyHandle cf)
    {
        using var utf8 = PooledUtf8.Encode(key);
        return Delete(utf8.First, cf);
    }

    // ── SingleDelete ─────────────────────────────────────────────────────────

    /// <summary>
    /// Queues a SingleDelete. Only valid when exactly one Put exists for the key
    /// (no prior Puts remain in the database for that key).
    /// </summary>
    public unsafe WriteBatch SingleDelete(ReadOnlySpan<byte> key)
    {
        fixed (byte* k = key)
            NativeMethods.rocksdb_writebatch_singledelete(Handle, k, (nuint)key.Length);
        return this;
    }

    /// <summary>Queues a SingleDelete in the specified column family.</summary>
    public unsafe WriteBatch SingleDelete(ReadOnlySpan<byte> key, ColumnFamilyHandle cf)
    {
        ArgumentNullException.ThrowIfNull(cf);
        fixed (byte* k = key)
            NativeMethods.rocksdb_writebatch_singledelete_cf(Handle, cf.Handle, k, (nuint)key.Length);
        return this;
    }

    // ── DeleteRange ──────────────────────────────────────────────────────────

    /// <summary>Queues a DeleteRange (deletes all keys in [startKey, endKey)) in the default column family.</summary>
    public unsafe WriteBatch DeleteRange(ReadOnlySpan<byte> startKey, ReadOnlySpan<byte> endKey)
    {
        fixed (byte* s = startKey)
        fixed (byte* e = endKey)
            NativeMethods.rocksdb_writebatch_delete_range(Handle, s, (nuint)startKey.Length, e, (nuint)endKey.Length);
        return this;
    }

    /// <summary>Queues a DeleteRange in the specified column family.</summary>
    public unsafe WriteBatch DeleteRange(ReadOnlySpan<byte> startKey, ReadOnlySpan<byte> endKey, ColumnFamilyHandle cf)
    {
        ArgumentNullException.ThrowIfNull(cf);
        fixed (byte* s = startKey)
        fixed (byte* e = endKey)
            NativeMethods.rocksdb_writebatch_delete_range_cf(Handle, cf.Handle, s, (nuint)startKey.Length, e, (nuint)endKey.Length);
        return this;
    }

    // ── Log data ─────────────────────────────────────────────────────────────

    /// <summary>Inserts a blob of user-defined log data into the WAL.</summary>
    public unsafe WriteBatch PutLogData(ReadOnlySpan<byte> blob)
    {
        fixed (byte* b = blob)
            NativeMethods.rocksdb_writebatch_put_log_data(Handle, b, (nuint)blob.Length);
        return this;
    }

    // ── Save points ──────────────────────────────────────────────────────────

    /// <summary>Marks a save point inside the batch.</summary>
    public WriteBatch SetSavePoint()
    {
        NativeMethods.rocksdb_writebatch_set_save_point(Handle);
        return this;
    }

    /// <summary>Rolls back to the most recent save point.</summary>
    public WriteBatch RollbackToSavePoint()
    {
        nint err = default;
        NativeMethods.rocksdb_writebatch_rollback_to_save_point(Handle, ref err);
        NativeMethods.ThrowOnError(err);
        return this;
    }

    /// <summary>Removes the most recent save point.</summary>
    public WriteBatch PopSavePoint()
    {
        nint err = default;
        NativeMethods.rocksdb_writebatch_pop_save_point(Handle, ref err);
        NativeMethods.ThrowOnError(err);
        return this;
    }

    // ── Raw data ─────────────────────────────────────────────────────────────

    /// <summary>Returns the serialized batch data as a byte array.</summary>
    /// <remarks>
    /// <see cref="FromData"/> turns the data back into a batch, in this process
    /// or in another one.
    /// </remarks>
    public unsafe byte[] GetData()
    {
        byte* ptr = NativeMethods.rocksdb_writebatch_data(Handle, out nuint size);
        return new ReadOnlySpan<byte>(ptr, checked((int)size)).ToArray();
    }

    /// <summary>
    /// Creates a batch from serialized batch data, as returned by
    /// <see cref="GetData"/>.
    /// </summary>
    /// <param name="data">The serialized batch. RocksDb copies it.</param>
    /// <returns>A new batch, which the caller must dispose.</returns>
    /// <remarks>
    /// <para>
    /// This is how a batch crosses a process boundary: one side sends the
    /// result of <see cref="GetData"/>, and the other rebuilds the batch and
    /// writes it. A batch read from the write-ahead log with
    /// <see cref="RocksDb.GetUpdatesSince"/> travels the same way, which is the
    /// basis of replication. See the replication guide.
    /// </para>
    /// <para>
    /// The data names column families by ID, not by name, so it writes to the
    /// same families only in a database whose family IDs match, such as one
    /// created from a checkpoint of the source.
    /// </para>
    /// <para>
    /// RocksDb checks only the 12-byte header here. Data that is not a
    /// serialized batch past that point fails when the batch is written, as a
    /// <see cref="RocksDbException"/>.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentException">
    /// <paramref name="data"/> is shorter than a batch header.
    /// </exception>
    public static unsafe WriteBatch FromData(ReadOnlySpan<byte> data)
    {
        // RocksDb reads the count from bytes 8 to 11 without checking the
        // length, so anything shorter would be read past its end.
        if (data.Length < HeaderSize)
        {
            throw new ArgumentException(
                $"Serialized batch data is at least {HeaderSize} bytes long; this is {data.Length}.",
                nameof(data));
        }

        fixed (byte* ptr = data)
        {
            return new WriteBatch(NativeMethods.rocksdb_writebatch_create_from(ptr, (nuint)data.Length));
        }
    }

    // WriteBatchInternal::kHeader: an 8-byte sequence number and a 4-byte count.
    private const int HeaderSize = 12;

    /// <summary>
    /// Verifies the batch's internal checksums, catching corruption before the
    /// batch is written.
    /// </summary>
    /// <remarks>
    /// Only meaningful when per-key protection was enabled for the batch, via
    /// <see cref="WriteOptions.ProtectionBytesPerKey"/>. Without it there is no
    /// checksum to check and the call simply succeeds.
    /// </remarks>
    /// <exception cref="RocksDbException">The batch is corrupt.</exception>
    public void VerifyChecksum()
    {
        nint err = default;
        NativeMethods.rocksdb_writebatch_verify_checksum(Handle, ref err);
        NativeMethods.ThrowOnError(err);
    }

    // ── Reading the batch back ───────────────────────────────────────────────

    /// <summary>
    /// Returns the operations in this batch, in the order they were queued.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The missing half of change-data-capture.
    /// <see cref="RocksDb.GetUpdatesSince(ulong, WalReadOptions)"/> hands back a batch of
    /// everything written since a sequence number, and without this there was
    /// no way to see what was in it. With it, a batch from the write-ahead log
    /// can be inspected, filtered or translated rather than only replayed
    /// wholesale.
    /// </para>
    /// <para>
    /// Column families appear as numeric ids, because that is what the batch
    /// records. Compare them against <see cref="ColumnFamilyHandle.Id"/>.
    /// </para>
    /// <para>
    /// The entries are copied out during the call, so the result stays valid
    /// after the batch is modified or disposed. RocksDb hands the callbacks
    /// pointers into its own memory that are only valid for the duration of
    /// iteration, so materialising is the only safe shape; it also keeps a
    /// caller's exception from having to cross the native boundary.
    /// </para>
    /// <para>
    /// Only the four kinds in <see cref="WriteBatchEntryKind"/> can be read
    /// back. The C API offers no callback for a single delete or a range
    /// delete, so a batch containing either cannot be reported faithfully and
    /// this throws rather than returning a list that quietly omits them. Use
    /// <see cref="GetData"/> for such a batch, or keep those operations out of
    /// batches you intend to read back.
    /// </para>
    /// </remarks>
    /// <exception cref="NotSupportedException">
    /// The batch contains a single delete or a range delete.
    /// </exception>
    public unsafe IReadOnlyList<WriteBatchEntry> Entries()
    {
        ThrowIfDisposed();

        var collected = new List<WriteBatchEntry>();

        // All four callbacks are always installed. RocksDb invokes the put,
        // delete and merge handlers without a null check, so omitting one would
        // terminate the process on a batch containing that kind of record. Only
        // the log-data handler is checked.
        GCHandle state = GCHandle.Alloc(collected);
        try
        {
            NativeMethods.rocksdb_writebatch_iterate_cf_ld(
                Handle,
                GCHandle.ToIntPtr(state),
                (nint)(delegate* unmanaged[Cdecl]<
                    nint, uint, byte*, nuint, byte*, nuint, void>)&CollectPut,
                (nint)(delegate* unmanaged[Cdecl]<nint, uint, byte*, nuint, void>)&CollectDelete,
                (nint)(delegate* unmanaged[Cdecl]<
                    nint, uint, byte*, nuint, byte*, nuint, void>)&CollectMerge,
                (nint)(delegate* unmanaged[Cdecl]<nint, byte*, nuint, void>)&CollectLogData);
        }
        finally
        {
            state.Free();
        }

        ThrowIfIncomplete(collected);
        return collected;
    }

    /// <summary>
    /// Fails when the batch held records the callbacks cannot report.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>rocksdb_writebatch_iterate_cf_ld</c> is the richest iteration the C
    /// API has, and it installs handlers for puts, deletes, merges and log
    /// data only. Single-delete and range-delete records fall through to the
    /// base handler, whose defaults ignore a default-column-family single
    /// delete and reject everything else. A rejection stops iteration, so a
    /// range delete costs not only itself but every record queued after it.
    /// The C API discards that status, leaving nothing to notice it by.
    /// </para>
    /// <para>
    /// The batch knows how many operations it holds, so comparing counts finds
    /// what the callbacks missed. Log data is excluded because RocksDb does not
    /// count it: it rides along in the write-ahead log but is not an operation
    /// on a key.
    /// </para>
    /// <para>
    /// Silence would be worse than an exception. The caller most likely to read
    /// a batch back is doing change data capture, and a delete that vanishes on
    /// the way out is the one loss they would never detect.
    /// </para>
    /// </remarks>
    private void ThrowIfIncomplete(List<WriteBatchEntry> collected)
    {
        int reported = 0;

        foreach (WriteBatchEntry entry in collected)
        {
            if (entry.Kind != WriteBatchEntryKind.LogData)
            {
                reported++;
            }
        }

        int total = Count;

        if (reported == total)
        {
            return;
        }

        throw new NotSupportedException(
            $"The batch holds {total} operations but only {reported} could be read " +
            "back. This happens when it contains a single delete or a range delete, " +
            "which the RocksDb C API provides no way to iterate. Use GetData to " +
            "read the batch in its serialized form instead.");
    }

    // Held in static fields so the delegates are not collected while native
    // code holds pointers to them.

    // Native entry points, not delegates. See Comparator for why. These were
    // already static, so the static readonly fields that held them existed only
    // to keep the delegate objects from being collected.

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static unsafe void CollectPut(nint state, uint cfId, byte* key, nuint keyLen, byte* value, nuint valueLen)
        => Collect(state, WriteBatchEntryKind.Put, cfId, key, keyLen, value, valueLen);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static unsafe void CollectMerge(nint state, uint cfId, byte* key, nuint keyLen, byte* value, nuint valueLen)
        => Collect(state, WriteBatchEntryKind.Merge, cfId, key, keyLen, value, valueLen);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static unsafe void CollectDelete(nint state, uint cfId, byte* key, nuint keyLen)
        => Collect(state, WriteBatchEntryKind.Delete, cfId, key, keyLen, value: null, valueLen: 0);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static unsafe void CollectLogData(nint state, byte* blob, nuint blobLen)
        => Collect(state, WriteBatchEntryKind.LogData, cfId: 0, key: null, keyLen: 0, blob, blobLen);

    private static unsafe void Collect(
        nint state, WriteBatchEntryKind kind, uint cfId, byte* key, nuint keyLen, byte* value, nuint valueLen)
    {
        try
        {
            if (GCHandle.FromIntPtr(state).Target is not List<WriteBatchEntry> collected)
            {
                return;
            }

            byte[] keyBytes = key is null ? [] : new ReadOnlySpan<byte>(key, checked((int)keyLen)).ToArray();
            byte[]? valueBytes = kind == WriteBatchEntryKind.Delete
                ? null
                : value is null ? [] : new ReadOnlySpan<byte>(value, checked((int)valueLen)).ToArray();

            collected.Add(new WriteBatchEntry(kind, cfId, keyBytes, valueBytes));
        }
        catch (Exception ex)
        {
            // A managed exception must not reach native code. Dropping the entry
            // is the only fallback available: RocksDb gives these callbacks no
            // way to report failure and does not check a result.
            RocksDbCallbacks.Report(nameof(Entries), ex, state);
        }
    }

    protected override void DisposeHandle()
    {
        NativeMethods.rocksdb_writebatch_destroy(Handle);
    }
}
