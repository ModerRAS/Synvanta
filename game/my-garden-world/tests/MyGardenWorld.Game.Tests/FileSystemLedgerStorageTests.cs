using System.ComponentModel;
using System.Diagnostics;
using MyGardenWorld.Game.LedgerStorage;
using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class FileSystemLedgerStorageTests
{
    private static string TempDir() => Path.Combine(Path.GetTempPath(), "mygarden-engine-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Lock_is_persistent_second_acquire_fails_and_release_keeps_the_file()
    {
        var dir = TempDir();
        var path = Path.Combine(dir, "ledger.json");
        try
        {
            var storage = new FileSystemLedgerStorage();
            var first = storage.TryAcquireExclusiveLock(path, "engine", out var error);
            Assert.NotNull(first);
            Assert.Null(error);
            var second = storage.TryAcquireExclusiveLock(path, "engine", out var busyError);
            Assert.Null(second);
            Assert.Equal("engine-lock-busy", busyError);
            first!.Dispose();
            // Persistent lock: releasing closes the handle but never deletes the file.
            Assert.True(File.Exists(path + ".lock"));
            var third = storage.TryAcquireExclusiveLock(path, "engine", out var error3);
            Assert.NotNull(third);
            Assert.Null(error3);
            third!.Dispose();
            Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Oversized_file_is_invalid_not_read()
    {
        var dir = TempDir();
        var path = Path.Combine(dir, "ledger.json");
        try
        {
            Directory.CreateDirectory(dir);
            File.WriteAllText(path, new string(' ', 1_048_577));
            var storage = new FileSystemLedgerStorage();
            Assert.Equal(LedgerFileReadKind.Invalid, storage.TryReadText(path, out var text));
            Assert.Null(text);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Independent_process_holding_the_lock_blocks_acquire_until_it_exits()
    {
        var dir = TempDir();
        var path = Path.Combine(dir, "ledger.json");
        var lockPath = path + ".lock";
        var holderScript = "-NoProfile -Command \"$s = [IO.FileStream]::new('" + lockPath + "', [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None); Start-Sleep -Seconds 60\"";
        Process? child = null;
        foreach (var shell in new[] { "powershell", "pwsh" })
        {
            var psi = new ProcessStartInfo(shell, holderScript)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            try { child = Process.Start(psi); break; }
            catch (Win32Exception) { child = null; }
        }
        try
        {
            var holder = child ?? throw new InvalidOperationException("No PowerShell shell (powershell/pwsh) available to hold the lock.");
            // Wait until the child actually holds the lock (bounded poll).
            var deadline = DateTime.UtcNow.AddSeconds(10);
            var storage = new FileSystemLedgerStorage();
            while (DateTime.UtcNow < deadline)
            {
                var probe = storage.TryAcquireExclusiveLock(path, "engine", out _);
                if (probe is null) break;
                probe.Dispose();
                Thread.Sleep(100);
            }
            var held = storage.TryAcquireExclusiveLock(path, "engine", out var busyError);
            Assert.Null(held);
            Assert.Equal("engine-lock-busy", busyError);
            holder.Kill(entireProcessTree: true);
            holder.WaitForExit(10000);
            var after = storage.TryAcquireExclusiveLock(path, "engine", out var errorAfter);
            Assert.NotNull(after);
            Assert.Null(errorAfter);
            after!.Dispose();
        }
        finally
        {
            if (child is not null && !child.HasExited)
            {
                child.Kill(entireProcessTree: true);
                child.WaitForExit(10000);
            }
            child?.Dispose();
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Readback_mismatch_restores_previous_target_and_leaves_no_leftovers()
    {
        var dir = TempDir();
        var path = Path.Combine(dir, "ledger.json");
        try
        {
            Directory.CreateDirectory(dir);
            File.WriteAllText(path, "previous");
            var storage = new FileSystemLedgerStorage(verifyOverride: (_, _) => false, faultHook: null);
            var ok = storage.TryWriteTextAtomic(path, "new");
            Assert.False(ok);
            Assert.Equal("previous", File.ReadAllText(path));
            Assert.Empty(Directory.GetFiles(dir, "*.bak"));
            Assert.Empty(Directory.GetFiles(dir, "*.tmp"));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Readback_mismatch_without_previous_target_removes_the_new_file()
    {
        var dir = TempDir();
        var path = Path.Combine(dir, "ledger.json");
        try
        {
            var storage = new FileSystemLedgerStorage(verifyOverride: (_, _) => false, faultHook: null);
            Assert.False(storage.TryWriteTextAtomic(path, "new"));
            Assert.False(File.Exists(path));
            Assert.Empty(Directory.GetFiles(dir, "*.bak"));
            Assert.Empty(Directory.GetFiles(dir, "*.tmp"));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Fault_between_backup_and_replacement_keeps_previous_target_readable()
    {
        var dir = TempDir();
        var path = Path.Combine(dir, "ledger.json");
        try
        {
            Directory.CreateDirectory(dir);
            File.WriteAllText(path, "previous");
            var writtenBefore = File.GetLastWriteTimeUtc(path);
            var storage = new FileSystemLedgerStorage(verifyOverride: null, faultHook: () => throw new IOException("injected fault between backup and replacement"));
            var ok = storage.TryWriteTextAtomic(path, "new");
            Assert.False(ok);
            // The previous target was never moved aside, so it is still in place.
            Assert.Equal(LedgerFileReadKind.Ok, storage.TryReadText(path, out var text));
            Assert.Equal("previous", text);
            Assert.Equal(writtenBefore, File.GetLastWriteTimeUtc(path));
            Assert.Empty(Directory.GetFiles(dir, "*.bak"));
            Assert.Empty(Directory.GetFiles(dir, "*.tmp"));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Fault_before_replacement_without_previous_target_leaves_no_file()
    {
        var dir = TempDir();
        var path = Path.Combine(dir, "ledger.json");
        try
        {
            var storage = new FileSystemLedgerStorage(verifyOverride: null, faultHook: () => throw new IOException("injected fault before replacement"));
            Assert.False(storage.TryWriteTextAtomic(path, "new"));
            Assert.False(File.Exists(path));
            Assert.Empty(Directory.GetFiles(dir, "*.bak"));
            Assert.Empty(Directory.GetFiles(dir, "*.tmp"));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Read_only_target_is_rejected_before_any_move()
    {
        var dir = TempDir();
        var path = Path.Combine(dir, "ledger.json");
        try
        {
            Directory.CreateDirectory(dir);
            File.WriteAllText(path, "previous");
            File.SetAttributes(path, FileAttributes.ReadOnly);
            var storage = new FileSystemLedgerStorage();
            Assert.False(storage.TryWriteTextAtomic(path, "new"));
            Assert.Equal("previous", File.ReadAllText(path));
            Assert.Empty(Directory.GetFiles(dir, "*.tmp"));
            Assert.Empty(Directory.GetFiles(dir, "*.bak"));
        }
        finally
        {
            if (File.Exists(path)) File.SetAttributes(path, FileAttributes.Normal);
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Successful_write_removes_backup_and_leaves_exact_content()
    {
        var dir = TempDir();
        var path = Path.Combine(dir, "ledger.json");
        try
        {
            Directory.CreateDirectory(dir);
            File.WriteAllText(path, "previous");
            var storage = new FileSystemLedgerStorage();
            Assert.True(storage.TryWriteTextAtomic(path, "new"));
            Assert.Equal("new", File.ReadAllText(path));
            Assert.Empty(Directory.GetFiles(dir, "*.bak"));
            Assert.Empty(Directory.GetFiles(dir, "*.tmp"));
            Assert.Equal(LedgerFileReadKind.Ok, storage.TryReadText(path, out var text));
            Assert.Equal("new", text);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Exactly_one_mib_write_and_read_round_trips()
    {
        var dir = TempDir();
        var path = Path.Combine(dir, "ledger.json");
        try
        {
            Directory.CreateDirectory(dir);
            var text = new string('a', 1_048_576);
            var storage = new FileSystemLedgerStorage();
            Assert.True(storage.TryWriteTextAtomic(path, text));
            Assert.Equal(1_048_576L, new FileInfo(path).Length);
            Assert.Equal(LedgerFileReadKind.Ok, storage.TryReadText(path, out var readBack));
            Assert.Equal(text, readBack);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Exactly_one_mib_read_from_disk_is_ok()
    {
        var dir = TempDir();
        var path = Path.Combine(dir, "ledger.json");
        try
        {
            Directory.CreateDirectory(dir);
            File.WriteAllText(path, new string(' ', 1_048_576));
            var storage = new FileSystemLedgerStorage();
            Assert.Equal(LedgerFileReadKind.Ok, storage.TryReadText(path, out var text));
            Assert.Equal(1_048_576, text!.Length);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Oversized_write_one_mib_plus_one_is_rejected_and_previous_target_unchanged()
    {
        var dir = TempDir();
        var path = Path.Combine(dir, "ledger.json");
        try
        {
            Directory.CreateDirectory(dir);
            File.WriteAllText(path, "previous");
            var storage = new FileSystemLedgerStorage();
            Assert.False(storage.TryWriteTextAtomic(path, new string('a', 1_048_577)));
            Assert.Equal("previous", File.ReadAllText(path));
            Assert.Empty(Directory.GetFiles(dir, "*.tmp"));
            Assert.Empty(Directory.GetFiles(dir, "*.bak"));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Oversized_write_without_previous_target_creates_no_file()
    {
        var dir = TempDir();
        var path = Path.Combine(dir, "ledger.json");
        try
        {
            Directory.CreateDirectory(dir);
            var storage = new FileSystemLedgerStorage();
            Assert.False(storage.TryWriteTextAtomic(path, new string('a', 1_048_577)));
            Assert.False(File.Exists(path));
            Assert.Empty(Directory.GetFiles(dir));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Write_limit_is_measured_in_utf8_bytes_not_characters()
    {
        var dir = TempDir();
        var path = Path.Combine(dir, "ledger.json");
        try
        {
            Directory.CreateDirectory(dir);
            var storage = new FileSystemLedgerStorage();
            // U+00E9 is 2 UTF-8 bytes: 524_288 copies are exactly 1 MiB and are accepted.
            var exact = new string('\u00e9', 524_288);
            Assert.True(storage.TryWriteTextAtomic(path, exact));
            Assert.Equal(1_048_576L, new FileInfo(path).Length);
            // 524_289 copies are 1_048_578 bytes although the character count is below 1 MiB.
            Assert.False(storage.TryWriteTextAtomic(path, new string('\u00e9', 524_289)));
            Assert.Equal(exact, File.ReadAllText(path));
            // U+1F600 is 4 UTF-8 bytes: 262_144 copies are exactly 1 MiB and are accepted.
            var emojiExact = string.Concat(Enumerable.Repeat("\U0001F600", 262_144));
            Assert.True(storage.TryWriteTextAtomic(path, emojiExact));
            Assert.Equal(1_048_576L, new FileInfo(path).Length);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Readback_is_bounded_at_one_mib_plus_one()
    {
        var dir = TempDir();
        var path = Path.Combine(dir, "ledger.json");
        try
        {
            Directory.CreateDirectory(dir);
            var storage = new FileSystemLedgerStorage();
            // A payload of exactly 1 MiB verifies through the bounded read-back.
            Assert.True(storage.TryWriteTextAtomic(path, new string('a', 1_048_576)));
            // The same boundary is enforced on a direct read of an over-limit file.
            File.WriteAllText(path, new string(' ', 1_048_577));
            Assert.Equal(LedgerFileReadKind.Invalid, storage.TryReadText(path, out var text));
            Assert.Null(text);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }
    [Fact]
    public void Directory_target_and_missing_parent_file_are_rejected()
    {
        var dir = TempDir();
        try
        {
            Directory.CreateDirectory(dir);
            var storage = new FileSystemLedgerStorage();
            Assert.False(storage.TryWriteTextAtomic(dir, "x"));
            var blocker = Path.Combine(dir, "blocker");
            File.WriteAllText(blocker, "file");
            Assert.False(storage.TryWriteTextAtomic(Path.Combine(blocker, "child.json"), "x"));
            Assert.Equal(LedgerFileReadKind.Invalid, storage.TryReadText(dir, out var text));
            Assert.Null(text);
            Assert.Equal(LedgerFileReadKind.Missing, storage.TryReadText(Path.Combine(dir, "absent.json"), out var missing));
            Assert.Null(missing);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }
}
