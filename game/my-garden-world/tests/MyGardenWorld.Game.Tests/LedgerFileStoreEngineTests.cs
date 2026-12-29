using System.ComponentModel;
using System.Diagnostics;
using MyGardenWorld.Game.LedgerStorage;

namespace MyGardenWorld.Game.Tests;

public sealed class LedgerFileStoreEngineTests
{
    private static string TempDir() => Path.Combine(Path.GetTempPath(), "mygarden-engine-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Lock_is_persistent_second_acquire_fails_and_release_keeps_the_file()
    {
        var dir = TempDir();
        var path = Path.Combine(dir, "ledger.json");
        try
        {
            var first = LedgerFileStoreEngine.TryAcquireExclusiveLock(path, "engine", out var error);
            Assert.NotNull(first);
            Assert.Null(error);
            var second = LedgerFileStoreEngine.TryAcquireExclusiveLock(path, "engine", out var busyError);
            Assert.Null(second);
            Assert.Equal("engine-lock-busy", busyError);
            first!.Dispose();
            // Persistent lock: releasing closes the handle but never deletes the file.
            Assert.True(File.Exists(path + ".lock"));
            var third = LedgerFileStoreEngine.TryAcquireExclusiveLock(path, "engine", out var error3);
            Assert.NotNull(third);
            Assert.Null(error3);
            third!.Dispose();
            Assert.True(PersistentLockReleasedProbe.IsReleased(path));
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
            while (DateTime.UtcNow < deadline)
            {
                var probe = LedgerFileStoreEngine.TryAcquireExclusiveLock(path, "engine", out _);
                if (probe is null) break;
                probe.Dispose();
                Thread.Sleep(100);
            }
            var held = LedgerFileStoreEngine.TryAcquireExclusiveLock(path, "engine", out var busyError);
            Assert.Null(held);
            Assert.Equal("engine-lock-busy", busyError);
            holder.Kill(entireProcessTree: true);
            holder.WaitForExit(10000);
            var after = LedgerFileStoreEngine.TryAcquireExclusiveLock(path, "engine", out var errorAfter);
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
            LedgerFileStoreEngine.VerifyOverrideForTests = (_, _) => false;
            var ok = LedgerFileStoreEngine.TryWriteTextAtomic(path, "new");
            Assert.False(ok);
            Assert.Equal("previous", File.ReadAllText(path));
            Assert.Empty(Directory.GetFiles(dir, "*.bak"));
            Assert.Empty(Directory.GetFiles(dir, "*.tmp"));
        }
        finally
        {
            LedgerFileStoreEngine.VerifyOverrideForTests = null;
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
            LedgerFileStoreEngine.VerifyOverrideForTests = (_, _) => false;
            Assert.False(LedgerFileStoreEngine.TryWriteTextAtomic(path, "new"));
            Assert.False(File.Exists(path));
            Assert.Empty(Directory.GetFiles(dir, "*.bak"));
            Assert.Empty(Directory.GetFiles(dir, "*.tmp"));
        }
        finally
        {
            LedgerFileStoreEngine.VerifyOverrideForTests = null;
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
            LedgerFileStoreEngine.FaultHookForTests = () => throw new IOException("injected fault between backup and replacement");
            var ok = LedgerFileStoreEngine.TryWriteTextAtomic(path, "new");
            Assert.False(ok);
            // The previous target was never moved aside, so it is still in place.
            Assert.Equal(LedgerFileReadKind.Ok, LedgerFileStoreEngine.TryReadText(path, out var text));
            Assert.Equal("previous", text);
            Assert.Equal(writtenBefore, File.GetLastWriteTimeUtc(path));
            Assert.Empty(Directory.GetFiles(dir, "*.bak"));
            Assert.Empty(Directory.GetFiles(dir, "*.tmp"));
        }
        finally
        {
            LedgerFileStoreEngine.FaultHookForTests = null;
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
            LedgerFileStoreEngine.FaultHookForTests = () => throw new IOException("injected fault before replacement");
            Assert.False(LedgerFileStoreEngine.TryWriteTextAtomic(path, "new"));
            Assert.False(File.Exists(path));
            Assert.Empty(Directory.GetFiles(dir, "*.bak"));
            Assert.Empty(Directory.GetFiles(dir, "*.tmp"));
        }
        finally
        {
            LedgerFileStoreEngine.FaultHookForTests = null;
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
            Assert.False(LedgerFileStoreEngine.TryWriteTextAtomic(path, "new"));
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
            Assert.True(LedgerFileStoreEngine.TryWriteTextAtomic(path, "new"));
            Assert.Equal("new", File.ReadAllText(path));
            Assert.Empty(Directory.GetFiles(dir, "*.bak"));
            Assert.Empty(Directory.GetFiles(dir, "*.tmp"));
            Assert.Equal(LedgerFileReadKind.Ok, LedgerFileStoreEngine.TryReadText(path, out var text));
            Assert.Equal("new", text);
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
            Assert.False(LedgerFileStoreEngine.TryWriteTextAtomic(dir, "x"));
            var blocker = Path.Combine(dir, "blocker");
            File.WriteAllText(blocker, "file");
            Assert.False(LedgerFileStoreEngine.TryWriteTextAtomic(Path.Combine(blocker, "child.json"), "x"));
            Assert.Equal(LedgerFileReadKind.Invalid, LedgerFileStoreEngine.TryReadText(dir, out var text));
            Assert.Null(text);
            Assert.Equal(LedgerFileReadKind.Missing, LedgerFileStoreEngine.TryReadText(Path.Combine(dir, "absent.json"), out var missing));
            Assert.Null(missing);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }
}
