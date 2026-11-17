using System.IO;
using ScreenshotApp.Core.Storage;
using Xunit;

namespace ScreenshotApp.Core.Tests;

public sealed class ScreenshotHistoryRepositoryTests
{
    private static ScreenshotHistoryEntry Entry(string path, int minutesAgo = 0) => new()
    {
        FilePath = path,
        CreatedAt = DateTimeOffset.Now.AddMinutes(-minutesAgo),
        Width = 100,
        Height = 50,
        FileSizeBytes = 1234,
        Format = "PNG",
    };

    [Fact]
    public void Add_InsertsNewestFirst()
    {
        using var temp = new TempDirectory();
        var repository = new ScreenshotHistoryRepository(temp.Combine("history.json"), 100);

        repository.Add(Entry(temp.Combine("a.png"), 5));
        repository.Add(Entry(temp.Combine("b.png"), 1));

        var items = repository.GetAll();
        Assert.Equal(2, items.Count);
        Assert.EndsWith("b.png", items[0].FilePath);
        Assert.EndsWith("a.png", items[1].FilePath);
    }

    [Fact]
    public void Add_DeduplicatesSamePath()
    {
        using var temp = new TempDirectory();
        var repository = new ScreenshotHistoryRepository(temp.Combine("history.json"), 100);
        var path = temp.Combine("a.png");

        repository.Add(Entry(path));
        repository.Add(Entry(path));

        Assert.Single(repository.GetAll());
    }

    [Fact]
    public void Add_EnforcesLimit()
    {
        using var temp = new TempDirectory();
        var repository = new ScreenshotHistoryRepository(temp.Combine("history.json"), 10);

        for (var index = 0; index < 15; index++)
        {
            repository.Add(Entry(temp.Combine($"shot{index}.png"), index));
        }

        Assert.Equal(10, repository.GetAll().Count);
    }

    [Fact]
    public void Remove_RemovesEntry()
    {
        using var temp = new TempDirectory();
        var repository = new ScreenshotHistoryRepository(temp.Combine("history.json"), 100);
        var path = temp.Combine("a.png");
        repository.Add(Entry(path));

        Assert.True(repository.Remove(path));
        Assert.Empty(repository.GetAll());
        Assert.False(repository.Remove(path));
    }

    [Fact]
    public void Clear_RemovesEverything()
    {
        using var temp = new TempDirectory();
        var repository = new ScreenshotHistoryRepository(temp.Combine("history.json"), 100);
        repository.Add(Entry(temp.Combine("a.png")));
        repository.Add(Entry(temp.Combine("b.png")));

        repository.Clear();

        Assert.Empty(repository.GetAll());
    }

    [Fact]
    public void RemoveMissingFiles_DropsEntriesWithoutFile()
    {
        using var temp = new TempDirectory();
        var existing = temp.Combine("existing.png");
        File.WriteAllText(existing, "x");

        var repository = new ScreenshotHistoryRepository(temp.Combine("history.json"), 100);
        repository.Add(Entry(existing));
        repository.Add(Entry(temp.Combine("missing.png")));

        var removed = repository.RemoveMissingFiles();

        Assert.Equal(1, removed);
        Assert.Single(repository.GetAll());
    }

    [Fact]
    public void LoweringLimit_TrimsAndPersistsImmediately()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("history.json");
        var repository = new ScreenshotHistoryRepository(path, 100);

        for (var index = 0; index < 20; index++)
        {
            repository.Add(Entry(temp.Combine($"shot{index}.png"), index));
        }

        var changed = false;
        repository.Changed += (_, _) => changed = true;

        repository.Limit = 10;

        Assert.Equal(10, repository.GetAll().Count);
        Assert.True(changed);
        Assert.Equal(10, new ScreenshotHistoryRepository(path, 100).GetAll().Count);
    }

    [Fact]
    public void CorruptedFile_IsPreservedForRecovery()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("history.json");
        File.WriteAllText(path, "{broken json");

        var repository = new ScreenshotHistoryRepository(path, 100);

        Assert.Empty(repository.GetAll());
        Assert.NotEmpty(Directory.GetFiles(temp.Path, "history.json.corrupt-*"));
    }

    [Fact]
    public void Repository_PersistsBetweenInstances()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("history.json");
        var first = new ScreenshotHistoryRepository(path, 100);
        first.Add(Entry(temp.Combine("a.png")));

        var second = new ScreenshotHistoryRepository(path, 100);

        Assert.Single(second.GetAll());
    }
}
