using Microsoft.Data.Sqlite;
using Vestige.Library;

namespace Vestige.Tests;

[TestClass]
public sealed class ReviewStoreTests
{
    private readonly TestWorkspace workspace = new();
    private static readonly PhotoIdentity First = new(@"旅行\照片.jpg", 1234, 638000000000000000);
    private static readonly PhotoIdentity Second = new("second.jpg", 5678, 638000000000000001);
    private ReviewStore OpenStore() => new(workspace.DatabasePath);

    [TestCleanup]
    public void Cleanup() => workspace.Dispose();

    [TestMethod]
    public void SavesAndLoadsPositionFromExplicitDatabasePath()
    {
        var position = new ReviewPosition(3, 4, ReviewFilter.Kept, 2, First.Path);
        OpenStore().SavePosition("shoot", position);

        Assert.IsTrue(File.Exists(workspace.DatabasePath));
        Assert.AreEqual(position, OpenStore().Load("shoot").Position);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void SavesAndLoadsRawReviewMode(bool includeRaw)
    {
        var position = new ReviewPosition(3, 4, ReviewFilter.All, 0, null, IncludeRaw: includeRaw);

        OpenStore().SavePosition("shoot", position);

        var loaded = OpenStore().Load("shoot").Position;
        Assert.AreEqual(position, loaded);
        Assert.AreEqual(includeRaw, loaded!.IncludeRaw);
    }

    [TestMethod]
    public void ExistingDatabaseWithoutRawModeDefaultsToExcluded()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(workspace.DatabasePath)!);
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = workspace.DatabasePath,
            Pooling = false
        }.ToString()))
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = """
                CREATE TABLE review_position (
                    folder TEXT PRIMARY KEY, rows INTEGER NOT NULL, columns INTEGER NOT NULL,
                    filter INTEGER NOT NULL, page INTEGER NOT NULL, image TEXT
                );
                INSERT INTO review_position (folder, rows, columns, filter, page, image)
                VALUES ('shoot', 3, 4, 1, 2, 'photo.jpg');
                CREATE TABLE review_decision (
                    folder TEXT NOT NULL, image TEXT NOT NULL, bytes INTEGER NOT NULL,
                    modified INTEGER NOT NULL, decision INTEGER NOT NULL,
                    PRIMARY KEY (folder, image, bytes, modified)
                );
                INSERT INTO review_decision (folder, image, bytes, modified, decision)
                VALUES ('shoot', 'photo.jpg', 123, 456, 1);
                """;
            command.ExecuteNonQuery();
        }

        var snapshot = OpenStore().Load("shoot");
        var expected = new ReviewPosition(3, 4, ReviewFilter.Pending, 2, "photo.jpg");
        Assert.AreEqual(expected, snapshot.Position);
        Assert.IsFalse(snapshot.Position!.IncludeRaw);
        Assert.AreEqual(Decision.Kept, snapshot.Decisions[new("photo.jpg", 123, 456)]);

        var updated = expected with { IncludeRaw = true };
        OpenStore().SavePosition("shoot", updated);
        Assert.AreEqual(updated, OpenStore().Load("shoot").Position);
    }

    [TestMethod]
    public void RawModeDefaultsToFalseAndCanBeDisabledAfterReopening()
    {
        Assert.IsFalse(new ReviewMode().IncludeRaw);
        var position = new ReviewPosition(3, 4, ReviewFilter.All, 0, null);
        Assert.IsFalse(position.IncludeRaw);
        OpenStore().SavePosition("shoot", position with { IncludeRaw = true });

        OpenStore().SavePosition("shoot", position);

        Assert.AreEqual(position, OpenStore().Load("shoot").Position);
    }

    [TestMethod]
    public void NewFolderHasNoPositionOrDecisions()
    {
        var snapshot = OpenStore().Load("shoot");

        Assert.IsNull(snapshot.Position);
        Assert.IsEmpty(snapshot.Decisions);
    }

    [TestMethod]
    public void UpdatingPositionReplacesPreviousValuesAndAllowsNullImage()
    {
        var store = OpenStore();
        store.SavePosition("shoot", new(3, 4, ReviewFilter.Kept, 2, First.Path));
        var latest = new ReviewPosition(2, 3, ReviewFilter.Pending, 0, null);

        store.SavePosition("shoot", latest);

        Assert.AreEqual(latest, OpenStore().Load("shoot").Position);
    }

    [TestMethod]
    public void DecisionsSurviveReopeningAndCanReturnToPending()
    {
        var store = OpenStore();
        Assert.IsTrue(store.SaveDecisions("shoot", [new(First, Decision.Pending, Decision.Kept)]));
        Assert.AreEqual(Decision.Kept, OpenStore().Load("shoot").Decisions[First]);
        Assert.IsTrue(OpenStore().SaveDecisions("shoot", [new(First, Decision.Kept, Decision.Rejected)]));
        Assert.AreEqual(Decision.Rejected, OpenStore().Load("shoot").Decisions[First]);

        Assert.IsTrue(OpenStore().SaveDecisions("shoot", [new(First, Decision.Rejected, Decision.Pending)]));

        Assert.IsEmpty(OpenStore().Load("shoot").Decisions);
    }

    [TestMethod]
    public void FoldersKeepIndependentPositionsAndDecisions()
    {
        var store = OpenStore();
        var firstPosition = new ReviewPosition(2, 3, ReviewFilter.Kept, 1, First.Path);
        var secondPosition = new ReviewPosition(3, 4, ReviewFilter.Rejected, 0, null);
        store.SavePosition("shoot-a", firstPosition);
        store.SavePosition("shoot-b", secondPosition);
        Assert.IsTrue(store.SaveDecisions("shoot-a", [new(First, Decision.Pending, Decision.Kept)]));
        Assert.IsTrue(store.SaveDecisions("shoot-b", [new(First, Decision.Pending, Decision.Rejected)]));

        var first = OpenStore().Load("shoot-a");
        var second = OpenStore().Load("shoot-b");
        Assert.AreEqual(firstPosition, first.Position);
        Assert.AreEqual(secondPosition, second.Position);
        Assert.AreEqual(Decision.Kept, first.Decisions[First]);
        Assert.AreEqual(Decision.Rejected, second.Decisions[First]);
    }

    [TestMethod]
    public void PathLengthAndModificationTimeEachDistinguishPhotoIdentity()
    {
        PhotoIdentity[] identities = [First, First with { Path = "other.jpg" },
            First with { Length = First.Length + 1 }, First with { ModifiedTicks = First.ModifiedTicks + 1 }];
        var store = OpenStore();
        Assert.IsTrue(store.SaveDecisions("shoot", [new(First, Decision.Pending, Decision.Kept)]));
        var initial = store.Load("shoot").Decisions;
        foreach (var identity in identities.Skip(1))
            Assert.IsFalse(initial.ContainsKey(identity));

        foreach (var identity in identities.Skip(1))
            Assert.IsTrue(store.SaveDecisions("shoot", [new(identity, Decision.Pending, Decision.Rejected)]));

        var decisions = OpenStore().Load("shoot").Decisions;
        Assert.HasCount(4, decisions);
        Assert.AreEqual(Decision.Kept, decisions[First]);
        foreach (var identity in identities.Skip(1))
            Assert.AreEqual(Decision.Rejected, decisions[identity]);
    }

    [TestMethod]
    public void ConflictRollsBackEarlierInsertUpdateAndDeleteInBatch()
    {
        var store = OpenStore();
        var third = new PhotoIdentity("third.jpg", 12, 34);
        var conflict = new PhotoIdentity("conflict.jpg", 56, 78);
        Assert.IsTrue(store.SaveDecisions("shoot", [new(Second, Decision.Pending, Decision.Kept),
            new(third, Decision.Pending, Decision.Rejected), new(conflict, Decision.Pending, Decision.Kept)]));

        var saved = store.SaveDecisions("shoot", [new(First, Decision.Pending, Decision.Kept),
            new(Second, Decision.Kept, Decision.Rejected), new(third, Decision.Rejected, Decision.Pending),
            new(conflict, Decision.Pending, Decision.Rejected)]);

        Assert.IsFalse(saved);
        var decisions = OpenStore().Load("shoot").Decisions;
        Assert.HasCount(3, decisions);
        Assert.IsFalse(decisions.ContainsKey(First));
        Assert.AreEqual(Decision.Kept, decisions[Second]);
        Assert.AreEqual(Decision.Rejected, decisions[third]);
        Assert.AreEqual(Decision.Kept, decisions[conflict]);
    }

    [TestMethod]
    public void StaleChangeFromAnotherInstanceDoesNotOverwriteDecision()
    {
        var firstWindow = OpenStore();
        var secondWindow = OpenStore();
        Assert.IsEmpty(secondWindow.Load("shoot").Decisions);
        Assert.IsTrue(firstWindow.SaveDecisions("shoot", [new(First, Decision.Pending, Decision.Kept)]));

        Assert.IsFalse(secondWindow.SaveDecisions("shoot", [new(First, Decision.Pending, Decision.Rejected)]));

        Assert.AreEqual(Decision.Kept, secondWindow.Load("shoot").Decisions[First]);
    }

    [TestMethod]
    public void ReversingBatchRestoresEachPhotosOwnPreviousDecision()
    {
        var store = OpenStore();
        Assert.IsTrue(store.SaveDecisions("shoot", [new(Second, Decision.Pending, Decision.Rejected)]));
        DecisionChange[] changes = [new(First, Decision.Pending, Decision.Kept),
            new(Second, Decision.Rejected, Decision.Kept)];
        Assert.IsTrue(store.SaveDecisions("shoot", changes));
        var marked = OpenStore().Load("shoot").Decisions;
        Assert.AreEqual(Decision.Kept, marked[First]);
        Assert.AreEqual(Decision.Kept, marked[Second]);

        Assert.IsTrue(store.SaveDecisions("shoot", changes.Select(change =>
            change with { Before = change.After, After = change.Before }).ToArray()));

        var restored = OpenStore().Load("shoot").Decisions;
        Assert.HasCount(1, restored);
        Assert.AreEqual(Decision.Rejected, restored[Second]);
    }

    [TestMethod]
    public void BackupAndRestoreReplaceAllRecordsAndKeepAutomaticSafetyCopy()
    {
        using var backupWorkspace = new TestWorkspace();
        var source = new ReviewStore(backupWorkspace.DatabasePath);
        var importedPosition = new ReviewPosition(4, 5, ReviewFilter.Rejected, 3, First.Path, IncludeRaw: true);
        source.SavePosition("imported shoot", importedPosition);
        Assert.IsTrue(source.SaveDecisions("imported shoot", [new(First, Decision.Pending, Decision.Rejected)]));
        string backup = Path.Combine(backupWorkspace.Root, "portable-review.db");
        source.BackupTo(backup);

        var current = OpenStore();
        current.SavePosition("existing shoot", new(2, 3, ReviewFilter.All, 0, null));
        string safety = current.RestoreFrom(backup);

        Assert.IsTrue(File.Exists(safety));
        Assert.IsFalse(File.Exists(safety + "-wal"));
        using (var backupDb = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = safety, Mode = SqliteOpenMode.ReadOnly, Pooling = false
        }.ToString()))
        {
            backupDb.Open();
            using var command = backupDb.CreateCommand();
            command.CommandText = "SELECT rows, columns, filter, page FROM review_position WHERE folder = 'existing shoot'";
            using var reader = command.ExecuteReader();
            Assert.IsTrue(reader.Read());
            CollectionAssert.AreEqual(new[] { 2, 3, 0, 0 }, new[] { reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2), reader.GetInt32(3) });
        }
        var restored = OpenStore().Load("imported shoot");
        Assert.AreEqual(importedPosition, restored.Position);
        Assert.AreEqual(Decision.Rejected, restored.Decisions[First]);
        Assert.IsNull(OpenStore().Load("existing shoot").Position);
    }

    [TestMethod]
    public void RestoringLegacyBackupAddsRawModeWithSafeDefault()
    {
        using var backupWorkspace = new TestWorkspace();
        Directory.CreateDirectory(Path.GetDirectoryName(backupWorkspace.DatabasePath)!);
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = backupWorkspace.DatabasePath, Pooling = false
        }.ToString()))
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = """
                CREATE TABLE review_position (
                    folder TEXT PRIMARY KEY, rows INTEGER NOT NULL, columns INTEGER NOT NULL,
                    filter INTEGER NOT NULL, page INTEGER NOT NULL, image TEXT
                );
                CREATE TABLE review_decision (
                    folder TEXT NOT NULL, image TEXT NOT NULL, bytes INTEGER NOT NULL,
                    modified INTEGER NOT NULL, decision INTEGER NOT NULL,
                    PRIMARY KEY (folder, image, bytes, modified)
                );
                INSERT INTO review_position (folder, rows, columns, filter, page, image)
                    VALUES ('legacy', 2, 3, 0, 0, NULL);
                """;
            command.ExecuteNonQuery();
        }

        OpenStore().RestoreFrom(backupWorkspace.DatabasePath);

        var restored = OpenStore().Load("legacy").Position;
        Assert.IsNotNull(restored);
        Assert.IsFalse(restored.IncludeRaw);
    }

    [TestMethod]
    public void InvalidBackupCannotChangeCurrentReviewData()
    {
        var current = OpenStore();
        current.SavePosition("shoot", new(3, 4, ReviewFilter.Kept, 2, First.Path));
        string invalid = workspace.CreateFile("not-a-backup.db", [1, 2, 3]);

        Assert.ThrowsExactly<SqliteException>(() => current.RestoreFrom(invalid));

        Assert.AreEqual(new ReviewPosition(3, 4, ReviewFilter.Kept, 2, First.Path), current.Load("shoot").Position);
        Assert.IsFalse(Directory.EnumerateFiles(Path.GetDirectoryName(workspace.DatabasePath)!,
            "review-before-restore-*.db").Any());
    }

    [TestMethod]
    public void SeparateDatabasePathsKeepIndependentState()
    {
        using var other = new TestWorkspace();
        Assert.IsTrue(OpenStore().SaveDecisions("shoot", [new(First, Decision.Pending, Decision.Kept)]));

        Assert.IsEmpty(new ReviewStore(other.DatabasePath).Load("shoot").Decisions);
        Assert.AreEqual(Decision.Kept, OpenStore().Load("shoot").Decisions[First]);
    }
}
