using Jornada.Modules.Platform.Maps;
using Shouldly;

namespace Jornada.Modules.Platform.Tests.Maps;

/// <summary>
/// The names of the fonts and of the icons of the style that <c>/map/glyphs</c> and <c>/map/sprites</c> take (ADR-022 §3; BLK-F1-010 part 10f-1, MAJOR of
/// #218): one font or one file of icons of the folder of the style, never a list, a path or another extension, so no request reaches another blob of the
/// container (the municipalities of INEGI).
/// </summary>
public sealed class MapFileNameTests
{
    [Theory]
    [InlineData("Noto Sans Regular")]
    [InlineData("Noto Sans Bold")]
    [InlineData("NotoSans")]
    [InlineData("Noto Sans Devanagari Regular v2")]
    public void One_font_of_the_style_is_a_font_name(string fontstack) => MapEndpoints.IsFontName(fontstack).ShouldBeTrue();

    [Theory]
    [InlineData("Noto Sans Regular,Arial Regular")] // a list of fonts: MapLibre asks one at a time with protomaps
    [InlineData("../../inegi")]
    [InlineData("..%2F..%2Finegi")]
    [InlineData("inegi/municipios")]
    [InlineData("Noto  Sans")] // two spaces
    [InlineData(" Noto Sans")]
    [InlineData("Noto Sans ")]
    [InlineData("Noto_Sans")]
    [InlineData("Noto Sans Regular.pbf")]
    [InlineData("A B C D E F G H I")] // more than eight words
    [InlineData("")]
    public void Any_other_name_is_not_one(string fontstack) => MapEndpoints.IsFontName(fontstack).ShouldBeFalse();

    [Theory]
    [InlineData("light.json", "application/json")]
    [InlineData("light.png", "image/png")]
    [InlineData("light@2x.json", "application/json")]
    [InlineData("light@2x.png", "image/png")]
    [InlineData("grayscale-v4.png", "image/png")]
    public void A_file_of_the_icons_of_the_style_is_served_with_its_media_type(string file, string contentType) =>
        MapEndpoints.SpriteContentType(file).ShouldBe(contentType);

    [Theory]
    [InlineData("Light.json")] // the names of the style are in lowercase
    [InlineData("light.svg")]
    [InlineData("light.JSON")]
    [InlineData("light@3x.png")]
    [InlineData("light")]
    [InlineData(".json")]
    [InlineData("4light.json")]
    [InlineData("../inegi/municipios.geojsons.gz")]
    [InlineData("..%2Finegi%2Fmunicipios.geojsons.gz")]
    [InlineData("light.json/../../inegi")]
    [InlineData("")]
    public void Any_other_file_is_not_one(string file) => MapEndpoints.SpriteContentType(file).ShouldBeNull();
}
