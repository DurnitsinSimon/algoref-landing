using System.Text.Json;
using Landing.Api.Landings;

namespace Landing.Api.Tests.Landings;

public class DocumentSafetyTests
{
    private static DocumentError? Validate(string fields)
    {
        var json = """
            {"app":"lp-editor","version":2,"name":"Fest","type":"event","siteStyle":{},
             "blocks":[{"id":"a","type":"cover",
            """ + fields + "}]}";
        return DocumentRules.Validate(JsonElement.Parse(json));
    }

    [Theory]
    [InlineData("<p>IT<br>2026</p><p><strong>Free</strong> &amp; open</p>")]
    [InlineData("2 &lt; 3")]
    [InlineData("<ul><li><em>One</em></li></ul>")]
    public void AllowsEditorFormatting(string title)
    {
        var content = JsonSerializer.Serialize(new { title });
        Assert.Null(Validate("\"content\":" + content));
    }

    [Theory]
    [InlineData(""" "content":{"title":"<script>"} """, "content.title")]
    [InlineData(""" "content":{"title":"<p style='color:red'>"} """, "content.title")]
    [InlineData(""" "content":{"title":"<br onload=''>"} """, "content.title")]
    [InlineData(""" "content":{"title":"<svg>"} """, "content.title")]
    [InlineData(""" "content":{"title":false} """, "content.title")]
    [InlineData(""" "content":{}, "hidden":true, "extra":[{"details":"<iframe>"}] """, "extra[0].details")]
    [InlineData(""" "content":{}, "image":{"src":"data:image/svg+xml,test"} """, "image.src")]
    [InlineData(""" "content":{}, "image":{"url":"#image"} """, "image.url")]
    [InlineData(""" "content":{}, "image":{"width":-1} """, "image.width")]
    [InlineData(""" "content":{}, "image":{"height":0} """, "image.height")]
    [InlineData(""" "content":{}, "showImage":"true" """, "showImage")]
    [InlineData(""" "content":{}, "sizes":[] """, "sizes")]
    [InlineData(""" "content":{}, "offsets":{"title":{"base":{"x":20000}}} """, "offsets.title.base.x")]
    [InlineData(""" "content":{}, "sizes":{"button":{"base":{"width":"100%;color:red"}}} """, "sizes.button.base.width")]
    [InlineData(""" "content":{}, "button":{"href":"javascript:void(0)"} """, "button.href")]
    [InlineData(""" "content":{}, "button":{"url":"//example.org"} """, "button.url")]
    [InlineData(""" "content":{}, "button":{"link":"http://example.org"} """, "button.link")]
    [InlineData(""" "content":{}, "buttonUrl":"https://name@example.org" """, "buttonUrl")]
    [InlineData(""" "content":{}, "segments":["admin"] """, "segments")]
    [InlineData(""" "content":{}, "color":"red;display:none" """, "color")]
    [InlineData(""" "content":{}, "bodyFont":"url(test)" """, "bodyFont")]
    [InlineData(""" "content":{}, "borderRadius":-1 """, "borderRadius")]
    public void ReportsExactField(string fields, string path) =>
        Assert.Equal($"content.blocks[0].{path}", Validate(fields)?.Path);

    [Theory]
    [InlineData("0px")]
    [InlineData("0.00%")]
    public void RejectsZeroLengths(string width)
    {
        var image = JsonSerializer.Serialize(new { width });
        Assert.Equal("content.blocks[0].image.width", Validate("\"content\":{}, \"image\":" + image)?.Path);
    }

    [Fact]
    public void AllowsLocalAndHttpsUrlsAndResponsiveValues() =>
        Assert.Null(Validate("""
            "content":{}, "href":"#courses", "buttonUrl":"/register?course=1",
            "image":{"src":"https://example.org/cover.png","width":400},
            "sizes":{"button":{"base":{"width":"100%"}}},"offsets":{"title":{"x":-8}}
            """));

    [Fact]
    public void LegacyDocumentsAreAlsoChecked()
    {
        var doc = JsonElement.Parse("""
            {"name":"Legacy","type":"school","theme":{},"blocks":[
                {"id":"a","type":"hero","props":{"title":"<iframe>"}}]}
            """);
        Assert.Equal("content.blocks[0].props.title", DocumentRules.Validate(doc)?.Path);
    }

    [Fact]
    public void RejectsDuplicateAndReservedKeys()
    {
        Assert.NotNull(Validate(""" "content":{}, "hidden":true, "hidden":false """));
        Assert.NotNull(Validate(""" "content":{}, "__proto__":{} """));
    }
}
