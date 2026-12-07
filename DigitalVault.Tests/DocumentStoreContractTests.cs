using DigitalVault.DAL.Storage;

// Hợp đồng chung của mọi IDocumentStore: kho tệp trên đĩa và kho trong PostgreSQL đều phải qua các kiểm tra này
static class DocumentStoreContractTests
{
    public static async Task Run(Action<bool, string> check, IDocumentStore store, string label)
    {
        var bytes = new byte[10 * 1024 * 1024];
        Random.Shared.NextBytes(bytes);
        bytes[0] = 0; bytes[1] = 255; bytes[2] = 0;

        var id = await store.Write(bytes, default);
        check(Guid.TryParseExact(id, "N", out _), $"{label}: write returns a 32-character hex identifier");
        check((await store.Read(id, default)).SequenceEqual(bytes), $"{label}: a 10 MiB binary document round-trips byte for byte");
        check(await store.Length(id, default) == bytes.LongLength, $"{label}: length reports the stored size");

        var other = await store.Write(new byte[] { 1, 2, 3 }, default);
        check(other != id, $"{label}: every write gets a new identifier");
        check((await store.Read(other, default)).SequenceEqual(new byte[] { 1, 2, 3 }), $"{label}: documents do not overwrite each other");

        var missing = Guid.NewGuid().ToString("N");
        check(await store.Length(missing, default) == 0, $"{label}: length of an unknown document is zero");
        var notFound = false;
        try { await store.Read(missing, default); }
        catch (FileNotFoundException) { notFound = true; }
        check(notFound, $"{label}: reading an unknown document throws FileNotFoundException");

        await store.Delete(id);
        var deleted = false;
        try { await store.Read(id, default); }
        catch (FileNotFoundException) { deleted = true; }
        check(deleted && await store.Length(id, default) == 0, $"{label}: a deleted document can no longer be read");
        await store.Delete(id);
        check(true, $"{label}: deleting twice does not throw");
        check((await store.Read(other, default)).Length == 3, $"{label}: deleting one document leaves the others");

        var invalid = 0;
        try { await store.Read("../etc/passwd", default); } catch (InvalidDataException) { invalid++; }
        try { await store.Delete("not-a-guid"); } catch (InvalidDataException) { invalid++; }
        check(invalid == 2, $"{label}: malformed identifiers are rejected");

        var ids = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => store.Write(new byte[] { (byte)i }, default)));
        var contents = await Task.WhenAll(ids.Select(x => store.Read(x, default)));
        check(ids.Distinct().Count() == 8 && contents.Select(c => c[0]).OrderBy(b => b).SequenceEqual(Enumerable.Range(0, 8).Select(b => (byte)b)), $"{label}: concurrent writes keep every document intact");

        foreach (var cleanup in ids.Append(other)) await store.Delete(cleanup);
    }
}
