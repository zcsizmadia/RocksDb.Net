using RocksDbNet;

// ─── Replication : a primary and a replica kept in step through the WAL ──────
// RocksDb has no replication of its own. This sample builds the smallest
// version of it from three RocksDb primitives:
//
//   - a checkpoint, to start the replica from a copy of the primary;
//   - GetUpdatesSince, to read the primary's write-ahead log from a sequence
//     number onwards;
//   - WriteBatch.GetData and WriteBatch.FromData, to move each batch as bytes.
//
// Both databases run in this one process, and "sending" is passing a byte
// array. In a real deployment ReadChanges runs on the primary, Apply runs on
// the replica, and the (sequence, bytes) pairs cross the network in between.
// See docs/articles/replication.md for the reasoning behind each step.

const string primaryPath = "replication_primary";
const string replicaPath = "replication_replica";

foreach (string dir in new[] { primaryPath, replicaPath })
{
    if (Directory.Exists(dir))
    {
        Directory.Delete(dir, true);
    }
}

// ── The primary keeps its write-ahead log for the replica to read ───────────
// Without retention, RocksDb deletes a log as soon as a flush makes it
// obsolete, and a replica that falls behind has nothing left to read.
RocksDb primary = RocksDb.Open(ReplicationOptions(), primaryPath);

primary.Put("user:1", "Ada");
primary.Put("user:2", "Grace");

// ── Start the replica from a checkpoint ────────────────────────────────────
// A checkpoint is a consistent copy of the database. The replica opened from
// it holds everything up to the primary's sequence number at that moment,
// and starts counting from the same number.
using (Checkpoint checkpoint = Checkpoint.Create(primary))
{
    checkpoint.CreateCheckpoint(replicaPath);
}

RocksDb replica = RocksDb.Open(ReplicationOptions(), replicaPath);
Console.WriteLine($"Replica started at sequence {replica.LatestSequenceNumber}");

// ── Writes on the primary reach the replica ────────────────────────────────
primary.Put("user:3", "Barbara");
primary.Delete("user:2");

using (var batch = new WriteBatch())
{
    batch.Put("user:4", "Margaret");
    batch.Put("user:5", "Katherine");
    primary.Write(batch);
}

int applied = Sync(primary, replica);
Console.WriteLine($"Applied {applied} batches; replica at sequence {replica.LatestSequenceNumber}, " +
    $"primary at {primary.LatestSequenceNumber}");

Console.WriteLine($"  user:2 on the replica: {replica.GetString("user:2") ?? "(deleted)"}");
Console.WriteLine($"  user:5 on the replica: {replica.GetString("user:5")}");

// ── A restarted replica resumes from where it stopped ──────────────────────
// It stores no position of its own: its sequence number is the position.
replica.Dispose();
primary.Put("user:6", "Hedy");
primary.Flush(); // rolls the log over; the retained copy is still readable

replica = RocksDb.Open(ReplicationOptions(), replicaPath);
Sync(primary, replica);
Console.WriteLine($"After a restart: user:6 on the replica is {replica.GetString("user:6")}");

// ── Planned switchover: the replica becomes the primary ────────────────────
// 1. Stop accepting writes on the primary. Here, nothing writes; a server
//    would refuse or hold new writes from this point.
// 2. Drain: the replica applies everything the primary has.
Sync(primary, replica);

// 3. The replica is now identical to the primary, so it can take writes.
//    Because it replayed the same batches, its own write-ahead log has the
//    same sequence numbers, and the old primary can follow it.
(RocksDb newPrimary, RocksDb newReplica) = (replica, primary);
newPrimary.Put("user:7", "Radia");
Sync(newPrimary, newReplica);
Console.WriteLine($"After the switchover: user:7 on the old primary is {newReplica.GetString("user:7")}");

newPrimary.Dispose();
newReplica.Dispose();

// ── The two halves of the protocol ─────────────────────────────────────────

// Reads every batch the replica does not have yet and applies it.
static int Sync(RocksDb from, RocksDb to)
{
    int count = 0;
    foreach ((ulong sequence, byte[] data) in ReadChanges(from, to.LatestSequenceNumber + 1))
    {
        Apply(to, sequence, data);
        count++;
    }

    return count;
}

// On the primary: the batches from `start` onwards, as bytes ready to send.
static List<(ulong Sequence, byte[] Data)> ReadChanges(RocksDb primary, ulong start, int maxBatches = 1000)
{
    var changes = new List<(ulong, byte[])>();

    // Asking for a sequence number the primary has not written yet is an
    // error rather than an empty result, so a caught-up replica stops here.
    if (start > primary.LatestSequenceNumber)
    {
        return changes;
    }

    using WalIterator wal = primary.GetUpdatesSince(start);
    foreach ((WriteBatch batch, ulong sequence) in wal.AsEnumerable())
    {
        changes.Add((sequence, batch.GetData()));
        if (changes.Count == maxBatches)
        {
            break;
        }
    }

    return changes;
}

// On the replica: applies one batch, or refuses one that does not follow on.
static void Apply(RocksDb replica, ulong sequence, byte[] data)
{
    using WriteBatch batch = WriteBatch.FromData(data);

    // Each write in a batch uses one sequence number, so applying the batch
    // moves the replica from `applied` to `last`.
    ulong applied = replica.LatestSequenceNumber;
    ulong last = sequence + (ulong)batch.Count - 1;

    if (last <= applied)
    {
        return; // already applied; a batch can be read twice after a retry
    }

    if (sequence != applied + 1)
    {
        // Either the primary no longer has the log the replica needs, or it
        // made a write that never reached the log. Both mean the replica can
        // no longer be trusted to match, so start it again from a checkpoint.
        throw new InvalidOperationException(
            $"The replica is at sequence {applied}, and the next batch starts at {sequence}.");
    }

    replica.Write(batch);
}

static DbOptions ReplicationOptions() => new()
{
    CreateIfMissing = true,

    // Keep obsolete logs for an hour, or up to 1 GB, for replicas to read.
    WalTtlSeconds = 3600,
    WalSizeLimitMb = 1024,
};
