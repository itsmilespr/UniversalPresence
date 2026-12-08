using UniversalPresence.Media;
using Xunit;

namespace UniversalPresence.Tests;

public class BrowserMetadataParserTests
{
    [Fact]
    public void SplitsArtistAndTitleFromAVevoChannel()
    {
        var (title, artist) = BrowserMetadataParser.Parse(
            "Adele - Hello (Official Music Video)", "AdeleVEVO", "Google Chrome");

        Assert.Equal("Hello", title);
        Assert.Equal("Adele", artist);
    }

    [Fact]
    public void RemovesPromotionalSuffixesWithoutArtist()
    {
        var (title, artist) = BrowserMetadataParser.Parse(
            "Ramonas - Himno [Lyrics] (HD)", "", "Firefox");

        Assert.Equal("Himno", title);
        Assert.Equal("Ramonas", artist);
    }

    [Fact]
    public void StripsTopicChannelFromArtist()
    {
        var (title, artist) = BrowserMetadataParser.Parse(
            "Himno", "Ramonas - Topic", "Microsoft Edge");

        Assert.Equal("Himno", title);
        Assert.Equal("Ramonas", artist);
    }

    [Fact]
    public void DoesNotTreatAVideoTitleAsASong()
    {
        var (title, artist) = BrowserMetadataParser.Parse(
            "How to cook - Easy recipe", "SomeChannel", "Google Chrome");

        Assert.Equal("How to cook - Easy recipe", title);
        Assert.Equal("SomeChannel", artist);
    }

    [Fact]
    public void KeepsADashInsideTheSongTitleWhenTheArtistIsKnown()
    {
        var (title, artist) = BrowserMetadataParser.Parse(
            "Ramonas - Himno - Live", "Ramonas", "Google Chrome");

        Assert.Equal("Himno - Live", title);
        Assert.Equal("Ramonas", artist);
    }

    [Fact]
    public void RemovesLocalisedPromotionalSuffixes()
    {
        var (title, artist) = BrowserMetadataParser.Parse(
            "Ramonas - Himno (Vídeo Oficial)", "", "Brave");

        Assert.Equal("Himno", title);
        Assert.Equal("Ramonas", artist);
    }

    [Fact]
    public void RemovesAVideoPrefix()
    {
        var (title, artist) = BrowserMetadataParser.Parse(
            "【MV】Ramonas - Himno", "", "Firefox");

        Assert.Equal("Himno", title);
        Assert.Equal("Ramonas", artist);
    }

    [Fact]
    public void TakesTheArtistFromAnArtistBulletAlbumField()
    {
        var (title, artist) = BrowserMetadataParser.Parse(
            "Himno", "Ramonas • Himnos", "Google Chrome");

        Assert.Equal("Himno", title);
        Assert.Equal("Ramonas", artist);
    }

    [Fact]
    public void IgnoresAServiceNameUsedAsArtist()
    {
        var (title, artist) = BrowserMetadataParser.Parse(
            "Ramonas - Himno", "YouTube Music", "Microsoft Edge");

        Assert.Equal("Himno", title);
        Assert.Equal("Ramonas", artist);
    }
}
