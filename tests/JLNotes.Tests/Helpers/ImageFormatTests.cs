using JLNotes.Helpers;

namespace JLNotes.Tests.Helpers;

public class ImageFormatTests
{
    [Fact]
    public void Picker_OffersOnlyFilesANoteTakesIn()
    {
        // A file-dialog filter is "label|patterns", here "Images|*.png;*.jpg;...". The
        // picker hands its files to the same check a drop goes through, so a type it
        // offered and the check refused would be dropped without a word.
        var parts = FlowDocumentHelper.ImagePickerFilter.Split('|');
        Assert.Equal(2, parts.Length);
        Assert.Equal("Images", parts[0]);
        var patterns = parts[1].Split(';');
        Assert.NotEmpty(patterns);
        Assert.All(patterns, p => Assert.True(p.StartsWith("*.") && FlowDocumentHelper.IsImageFile("picked" + p[1..]), p));
    }

    [Theory]
    [InlineData("shot.png", true)]
    [InlineData(@"C:\Users\me\Pictures\Photo.JpEg", true)]
    [InlineData("notes.txt", false)]
    [InlineData("shot.png.zip", false)]
    [InlineData("png", false)]
    public void IsImageFile_GoesByExtension_InAnyCase(string path, bool isImage) =>
        Assert.Equal(isImage, FlowDocumentHelper.IsImageFile(path));
}
