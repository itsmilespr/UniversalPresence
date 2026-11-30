using UniversalPresence.Media;
using Xunit;

namespace UniversalPresence.Tests;

public class ArtworkLookupServiceTests
{
    [Fact]
    public void ExactAlbumBeatsAnotherEdition()
    {
        var studio = ArtworkLookupService.ScoreCandidate(
            "Himno", "Ramonas", "Himno",
            "Himno", "Ramonas", "Himno");

        var live = ArtworkLookupService.ScoreCandidate(
            "Himno (En Vivo)", "Ramonas", "Himno (En Vivo)",
            "Himno", "Ramonas", "Himno");

        Assert.NotNull(studio);
        Assert.NotNull(live);
        Assert.True(studio > live);
    }

    [Fact]
    public void RejectsAnotherArtist()
    {
        Assert.Null(ArtworkLookupService.ScoreCandidate(
            "Himno", "Otra Banda", "Himno",
            "Himno", "Ramonas", "Himno"));
    }

    [Fact]
    public void RequiresAlbumWhenArtistIsMissing()
    {
        Assert.Null(ArtworkLookupService.ScoreCandidate(
            "Himno", null, null,
            "Himno", "", ""));

        Assert.NotNull(ArtworkLookupService.ScoreCandidate(
            "Himno", null, "Himno",
            "Himno", "", "Himno"));
    }

    [Fact]
    public void RejectsUnrelatedTitle()
    {
        Assert.Null(ArtworkLookupService.ScoreCandidate(
            "Otra Canción", "Ramonas", "Himno",
            "Himno", "Ramonas", "Himno"));
    }
}
