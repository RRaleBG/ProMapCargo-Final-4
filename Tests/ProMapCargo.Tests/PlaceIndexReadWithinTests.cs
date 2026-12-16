using ProMapCargo.OfflineRouting;

namespace ProMapCargo.Tests;

public class PlaceIndexReadWithinTests
{
    [Fact]
    public void Gives_the_same_places_as_the_whole_index()
    {
        var kinds = new[] { PlaceKind.Street, PlaceKind.Fuel, PlaceKind.City, PlaceKind.TruckParking };
        // More than one buffer of data, with Cyrillic and names longer than 127 bytes (two length bytes).
        var all = Enumerable.Range(0, 20_000).Select(i => PlaceEntry.Create(kinds[i % 4],
            i % 50 == 1 ? new string('Ш', 90) + i : $"Пумпа {i}", $"Београд {i % 7}", 44 + i % 100 / 100d, 20 + i % 90 / 100d, i)).ToList();
        using var file = new MemoryStream();
        new PlaceIndex(all).Write(file);

        file.Position = 0;
        var read = PlaceIndex.ReadWithin(file, new HashSet<PlaceKind> { PlaceKind.Fuel, PlaceKind.TruckParking }, 44.2, 20.1, 44.7, 20.6);

        file.Position = 0;
        var expected = PlaceIndex.Read(file).Entries
            .Where(p => p.Kind is PlaceKind.Fuel or PlaceKind.TruckParking && p.Lat is >= 44.2 and <= 44.7 && p.Lon is >= 20.1 and <= 20.6).ToList();
        Assert.NotEmpty(expected);
        Assert.Equal(expected, read);
    }

    [Fact]
    public void Refuses_another_file()
        => Assert.Throws<InvalidDataException>(() => PlaceIndex.ReadWithin(new MemoryStream(new byte[64]), new HashSet<PlaceKind>(), 0, 0, 1, 1));
}
