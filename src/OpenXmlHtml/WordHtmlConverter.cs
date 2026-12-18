using A = DocumentFormat.OpenXml.Drawing;
using DW = DocumentFormat.OpenXml.Drawing.Wordprocessing;
using PIC = DocumentFormat.OpenXml.Drawing.Pictures;

namespace OpenXmlHtml;

/// <summary>
/// Converts HTML to OpenXml Wordprocessing elements for use in docx documents.
/// </summary>
public static class WordHtmlConverter
{
    /// <summary>
    /// Converts HTML to a list of Paragraph elements suitable for inserting into a Word document body.
    /// </summary>
    public static List<Paragraph> ToParagraphs(string html) =>
        ToParagraphs(html, null);

    /// <summary>
    /// Converts HTML to a list of Paragraph elements, embedding images into the given MainDocumentPart.
    /// </summary>
    public static List<Paragraph> ToParagraphs(string html, MainDocumentPart? main) =>
        ToParagraphsCore(HtmlSegmentParser.Parse(html, null, main != null), main, null);

    /// <summary>
    /// Converts HTML to a list of Paragraph elements, with settings controlling remote image resolution.
    /// </summary>
    public static List<Paragraph> ToParagraphs(string html, MainDocumentPart? main, HtmlConvertSettings settings) =>
        ToParagraphsCore(HtmlSegmentParser.Parse(html, settings, main != null), main, settings);

    /// <summary>
    /// The hyperlink for an anchor's href, or none when it cannot be expressed.
    /// </summary>
    /// <remarks>
    /// A "#name" href addresses this document, so it is an anchor on the hyperlink rather than a
    /// relationship to somewhere outside it — and needs no <see cref="MainDocumentPart"/>, which is
    /// what lets a bookmark link survive a conversion that has no document to register against.
    /// Anything else needs an absolute url and a part to register it with; a relative one has no
    /// base to resolve against here, so it stays text and keeps its " (url)".
    /// </remarks>
    static bool TryBuildHyperlink(string url, MainDocumentPart? main, out Hyperlink hyperlink)
    {
        if (url.Length > 1 &&
            url[0] == '#')
        {
            hyperlink = new()
            {
                Anchor = url[1..]
            };
            return true;
        }

        if (main != null &&
            LinkTarget.TryParseAbsolute(url, out var uri))
        {
            hyperlink = new()
            {
                Id = main.AddHyperlinkRelationship(uri, true, PartRelationshipId.Next(main, "rLink")).Id
            };
            return true;
        }

        hyperlink = new();
        return false;
    }

    static List<Paragraph> ToParagraphsCore(List<TextSegment> segments, MainDocumentPart? main, HtmlConvertSettings? settings)
    {
        var paragraphs = new List<Paragraph>();
        var currentRuns = new List<OpenXmlElement>();
        var imageIndex = LastImageIndex(main);
        var storedImages = new Dictionary<string, StoredImage>();
        var listDepth = 0;
        var linkedLastSegment = false;
        string? openLinkUrl = null;

        foreach (var segment in segments)
        {
            if (segment.IsLineBreak)
            {
                currentRuns.Add(new Run(new Break()));
                continue;
            }

            if (segment.Text == "\n")
            {
                paragraphs.Add(BuildParagraph(currentRuns, listDepth));
                currentRuns = [];
                listDepth = 0;
                // A hyperlink cannot span paragraphs, so the next one starts its own.
                openLinkUrl = null;
                continue;
            }

            var text = segment.Text;
            if (segment.Format.Image is { } image)
            {
                if (main != null)
                {
                    imageIndex++;
                    currentRuns.Add(BuildImageRun(main, image, imageIndex, storedImages));
                    continue;
                }

                // Nowhere to put the image, so its alt text stands in for it.
                Diagnostic.UnsupportedElement(settings, image.SourceTag, WordContentBuilder.NoMainPartForImages);
                if (string.IsNullOrEmpty(image.AltText))
                {
                    continue;
                }

                // ReSharper disable once RedundantSuppressNullableWarningExpression
                text = image.AltText!;
            }

            if (segment.Format.ListDepth > 0)
            {
                listDepth = segment.Format.ListDepth;
                text = text.TrimStart();
            }

            // The " (url)" an anchor trails says where the link went, which a paragraph that has
            // just linked the text says better. Dropped only when the link was actually built, or
            // the target would be lost with nothing carrying it.
            if (segment.IsLinkUrl && linkedLastSegment)
            {
                linkedLastSegment = false;
                continue;
            }

            linkedLastSegment = false;

            var run = new Run();

            if (segment.Format.HasFormatting)
            {
                run.Append(BuildWordRunProperties(segment.Format));
            }

            WordContentBuilder.AppendText(run, WordContentBuilder.ApplyTextTransform(text, segment.Format));

            // Text inside an anchor becomes a real hyperlink rather than text merely coloured to
            // look like one. Consecutive runs under the same target join the hyperlink already
            // open, so formatting within an anchor neither splits it into several links nor
            // registers a relationship per run.
            if (segment.Format.LinkUrl is { } url)
            {
                if (url == openLinkUrl &&
                    currentRuns.Count > 0 &&
                    currentRuns[^1] is Hyperlink open)
                {
                    open.Append(run);
                    linkedLastSegment = true;
                    continue;
                }

                if (TryBuildHyperlink(url, main, out var hyperlink))
                {
                    hyperlink.Append(run);
                    currentRuns.Add(hyperlink);
                    openLinkUrl = url;
                    linkedLastSegment = true;
                    continue;
                }
            }

            openLinkUrl = null;
            currentRuns.Add(run);
        }

        if (currentRuns.Count > 0)
        {
            paragraphs.Add(BuildParagraph(currentRuns, listDepth));
        }

        if (paragraphs.Count == 0)
        {
            paragraphs.Add(new());
        }

        return paragraphs;
    }

    /// <summary>
    /// Converts HTML to a list of OpenXml elements (paragraphs, tables, etc.) for inserting into a Word document body.
    /// </summary>
    public static List<OpenXmlElement> ToElements(string html) =>
        ToElements(html, null);

    /// <summary>
    /// Converts HTML to a list of OpenXml elements, embedding images into the given MainDocumentPart.
    /// </summary>
    public static List<OpenXmlElement> ToElements(string html, MainDocumentPart? main) =>
        WordContentBuilder.Build(html, main);

    /// <summary>
    /// Converts HTML to a list of OpenXml elements, with settings controlling remote image resolution.
    /// </summary>
    public static List<OpenXmlElement> ToElements(string html, MainDocumentPart? main, HtmlConvertSettings settings) =>
        WordContentBuilder.Build(html, main, settings);

    /// <summary>
    /// Appends HTML content as paragraphs to a Word document body.
    /// </summary>
    public static void AppendHtml(Body body, string html) =>
        AppendHtml(body, html, null);

    /// <summary>
    /// Appends HTML content to a Word document body, embedding images into the given MainDocumentPart.
    /// </summary>
    public static void AppendHtml(Body body, string html, MainDocumentPart? main) =>
        AppendToBody(body, ToElements(html, main));

    /// <summary>
    /// Appends HTML content to a Word document body, with settings controlling remote image resolution.
    /// </summary>
    public static void AppendHtml(Body body, string html, MainDocumentPart? main, HtmlConvertSettings settings) =>
        AppendToBody(body, ToElements(html, main, settings));

    // The body-level sectPr must stay the body's last child (CT_Body). Once SetHeader/SetFooter
    // (or the caller) has added one, appended content goes in front of it rather than after it.
    static void AppendToBody(Body body, List<OpenXmlElement> elements)
    {
        if (body.LastChild is SectionProperties sectionProperties)
        {
            foreach (var element in elements)
            {
                sectionProperties.InsertBeforeSelf(element);
            }

            return;
        }

        foreach (var element in elements)
        {
            body.AppendChild(element);
        }
    }

    /// <summary>
    /// Converts an HTML string to a docx file written to the given stream.
    /// </summary>
    public static void ConvertToDocx(string html, Stream stream)
    {
        using var document = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document);
        var main = document.AddMainDocumentPart();
        // AddMainDocumentPart generates a random relationship id; pin it so the package is
        // byte-reproducible.
        document.ChangeIdOfPart(main, "rMainDocument");
        var body = new Body();
        AppendHtml(body, html, main);
        EnsureSectionProperties(body, AtPageParser.Parse(html));
        main.Document = new(body);
    }

    /// <summary>
    /// Converts HTML from a stream to a docx file written to the given stream.
    /// </summary>
    public static void ConvertToDocx(Stream htmlStream, Stream docxStream)
    {
        using var reader = new StreamReader(htmlStream);
        var html = reader.ReadToEnd();
        ConvertToDocx(html, docxStream);
    }

    /// <summary>
    /// Converts an HTML file to a docx file.
    /// </summary>
    public static void ConvertFileToDocx(string htmlPath, string docxPath)
    {
        var html = File.ReadAllText(htmlPath);
        using var stream = File.Create(docxPath);
        ConvertToDocx(html, stream);
    }

    /// <summary>
    /// Converts an HTML string to a docx file, with settings controlling remote image resolution.
    /// </summary>
    public static void ConvertToDocx(string html, Stream stream, HtmlConvertSettings settings)
    {
        using var document = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document);
        var main = document.AddMainDocumentPart();
        // AddMainDocumentPart generates a random relationship id; pin it so the package is
        // byte-reproducible.
        document.ChangeIdOfPart(main, "rMainDocument");
        var body = new Body();
        AppendHtml(body, html, main, settings);
        EnsureSectionProperties(body, AtPageParser.Parse(html));
        main.Document = new(body);
    }

    /// <summary>
    /// Converts HTML from a stream to a docx file, with settings controlling remote image resolution.
    /// </summary>
    public static void ConvertToDocx(Stream htmlStream, Stream docxStream, HtmlConvertSettings settings)
    {
        using var reader = new StreamReader(htmlStream);
        var html = reader.ReadToEnd();
        ConvertToDocx(html, docxStream, settings);
    }

    /// <summary>
    /// Converts an HTML file to a docx file, with settings controlling remote image resolution.
    /// </summary>
    public static void ConvertFileToDocx(string htmlPath, string docxPath, HtmlConvertSettings settings)
    {
        var html = File.ReadAllText(htmlPath);
        using var stream = File.Create(docxPath);
        ConvertToDocx(html, stream, settings);
    }

    /// <summary>
    /// Sets the default header of a Word document from HTML content.
    /// </summary>
    public static void SetHeader(MainDocumentPart main, string html)
    {
        var headerPart = main.AddNewPart<HeaderPart>(PartRelationshipId.Next(main, "rHeader"));
        var header = new Header();
        foreach (var element in WordContentBuilder.Build(html, main, null, headerPart))
        {
            header.Append(element);
        }

        headerPart.Header = header;
        EnsureHeaderFooterReference(
            main,
            new HeaderReference
            {
                Type = HeaderFooterValues.Default,
                Id = main.GetIdOfPart(headerPart)
            });
    }

    /// <summary>
    /// Sets the default header of a Word document from HTML content, with settings controlling remote image resolution.
    /// </summary>
    public static void SetHeader(MainDocumentPart main, string html, HtmlConvertSettings settings)
    {
        var headerPart = main.AddNewPart<HeaderPart>(PartRelationshipId.Next(main, "rHeader"));
        var header = new Header();
        foreach (var element in WordContentBuilder.Build(html, main, settings, headerPart))
        {
            header.Append(element);
        }

        headerPart.Header = header;
        EnsureHeaderFooterReference(
            main,
            new HeaderReference
            {
                Type = HeaderFooterValues.Default,
                Id = main.GetIdOfPart(headerPart)
            });
    }

    /// <summary>
    /// Sets the default footer of a Word document from HTML content.
    /// </summary>
    public static void SetFooter(MainDocumentPart main, string html)
    {
        var footerPart = main.AddNewPart<FooterPart>(PartRelationshipId.Next(main, "rFooter"));
        var footer = new Footer();
        foreach (var element in WordContentBuilder.Build(html, main, null, footerPart))
        {
            footer.Append(element);
        }

        footerPart.Footer = footer;
        EnsureHeaderFooterReference(
            main,
            new FooterReference
            {
                Type = HeaderFooterValues.Default,
                Id = main.GetIdOfPart(footerPart)
            });
    }

    /// <summary>
    /// Sets the default footer of a Word document from HTML content, with settings controlling remote image resolution.
    /// </summary>
    public static void SetFooter(MainDocumentPart main, string html, HtmlConvertSettings settings)
    {
        var footerPart = main.AddNewPart<FooterPart>(PartRelationshipId.Next(main, "rFooter"));
        var footer = new Footer();
        foreach (var element in WordContentBuilder.Build(html, main, settings, footerPart))
        {
            footer.Append(element);
        }

        footerPart.Footer = footer;
        EnsureHeaderFooterReference(
            main,
            new FooterReference
            {
                Type = HeaderFooterValues.Default,
                Id = main.GetIdOfPart(footerPart)
            });
    }

    static void EnsureHeaderFooterReference(MainDocumentPart main, OpenXmlElement reference)
    {
        var body = main.Document?.Body;
        if (body == null)
        {
            return;
        }

        var sectionProps = EnsureSectionProperties(body);

        // The references open the sectPr sequence, ahead of the page size and margins
        // EnsureSectionProperties has already put there. Appending leaves them behind it, which Word
        // repairs on open and a stricter reader rejects.
        var last = sectionProps.ChildElements
            .LastOrDefault(_ => _ is HeaderReference or FooterReference);
        if (last == null)
        {
            sectionProps.InsertAt(reference, 0);
        }
        else
        {
            last.InsertAfterSelf(reference);
        }
    }

    // A4 in twips; emitted so rendering is not subject to the host system's
    // regional paper-size default (e.g. CI rendering Letter vs dev rendering A4).
    internal static SectionProperties EnsureSectionProperties(Body body) =>
        EnsureSectionProperties(body, null);

    internal static SectionProperties EnsureSectionProperties(Body body, AtPageLayout? layout)
    {
        var sectionProps = body.GetFirstChild<SectionProperties>();
        if (sectionProps != null)
        {
            return sectionProps;
        }

        var pageSize = new PageSize
        {
            Width = (uint) PositiveOr(layout?.WidthTwips, 11906),
            Height = (uint) PositiveOr(layout?.HeightTwips, 16838)
        };

        if (layout?.Landscape == true)
        {
            pageSize.Orient = PageOrientationValues.Landscape;
        }

        var pageMargin = new PageMargin
        {
            Top = layout?.MarginTopTwips ?? 1440,
            Right = (uint) Math.Max(0, layout?.MarginRightTwips ?? 1440),
            Bottom = layout?.MarginBottomTwips ?? 1440,
            Left = (uint) Math.Max(0, layout?.MarginLeftTwips ?? 1440),
            Header = 720,
            Footer = 720,
            Gutter = 0
        };

        sectionProps = new(pageSize, pageMargin);

        if (layout?.ColumnCount is { } cc and > 1)
        {
            sectionProps.Append(
                new Columns
                {
                    ColumnCount = (short) cc,
                    EqualWidth = true
                });
        }

        body.Append(sectionProps);
        return sectionProps;
    }

    // A page has to have a size. One that is zero or negative falls back to the default rather
    // than being cast to unsigned, where a negative wraps round to four billion.
    static int PositiveOr(int? value, int fallback)
    {
        if (value is > 0)
        {
            return value.Value;
        }

        return fallback;
    }

    internal static Paragraph BuildParagraph(List<OpenXmlElement> runs, int listDepth = 0)
    {
        var paragraph = new Paragraph();

        if (listDepth > 0)
        {
            paragraph.ParagraphProperties = new(
                new Indentation
                {
                    Left = (listDepth * 240).ToString()
                });
        }

        foreach (var run in runs)
        {
            paragraph.Append(run);
        }

        return paragraph;
    }

    internal static RunProperties BuildWordRunProperties(in FormatState format)
    {
        var props = new RunProperties();

        if (format.RunStyleId != null)
        {
            props.Append(
                new RunStyle
                {
                    Val = format.RunStyleId
                });
        }

        // Children are appended in OOXML CT_RPr schema order (rFonts, b, i, smallCaps,
        // strike, shadow, color, spacing, w, sz, u, bdr, shd, vertAlign, rtl). Out-of-order
        // children produce schema-invalid runs that strict consumers reject.
        if (format.FontFamily != null)
        {
            props.Append(
                new RunFonts
                {
                    Ascii = format.FontFamily,
                    HighAnsi = format.FontFamily
                });
        }

        if (format.Bold == true)
        {
            props.Append(new Bold());
        }
        else if (format.Bold == false)
        {
            props.Append(new Bold
            {
                Val = false
            });
        }

        if (format.Italic == true)
        {
            props.Append(new Italic());
        }
        else if (format.Italic == false)
        {
            props.Append(new Italic
            {
                Val = false
            });
        }

        if (format.SmallCaps == true)
        {
            props.Append(new SmallCaps());
        }
        else if (format.SmallCaps == false)
        {
            props.Append(new SmallCaps
            {
                Val = false
            });
        }

        if (format.Strikethrough)
        {
            props.Append(new Strike());
        }

        if (format.Shadow == true)
        {
            props.Append(new Shadow());
        }
        else if (format.Shadow == false)
        {
            props.Append(
                new Shadow
                {
                    Val = false
                });
        }

        if (format.Color != null)
        {
            props.Append(
                new Color
                {
                    Val = format.Color
                });
        }

        if (format.CharacterSpacingTwips != null)
        {
            props.Append(
                new Spacing
                {
                    Val = format.CharacterSpacingTwips.Value
                });
        }

        if (format.CharacterScale != null)
        {
            props.Append(
                new CharacterScale
                {
                    Val = format.CharacterScale.Value
                });
        }

        if (format.FontSizePt != null)
        {
            // Rounded, not truncated. A browser writes 10pt as 13.3333px, which is 19.99995
            // half-points: cut off, that is 9.5pt, and 16pt (21.3333px) came out as 15.5pt.
            var halfPoints = (int) Math.Round(format.FontSizePt.Value * 2, MidpointRounding.AwayFromZero);
            props.Append(
                new FontSize
                {
                    Val = halfPoints.ToString()
                });
        }

        if (format.UnderlineStyle != null)
        {
            var underline = new Underline
            {
                Val = format.UnderlineStyle
            };
            if (format.UnderlineColor != null)
            {
                underline.Color = format.UnderlineColor;
            }

            props.Append(underline);
        }

        if (format.Border != null &&
            format.Border.Style != BorderValues.None)
        {
            props.Append(
                new Border
                {
                    Val = format.Border.Style,
                    Size = (uint) format.Border.SizeEighths,
                    Space = 1,
                    Color = format.Border.Color ?? "auto"
                });
        }

        if (format.BackgroundColor != null)
        {
            props.Append(
                new Shading
                {
                    Val = ShadingPatternValues.Clear,
                    Fill = format.BackgroundColor
                });
        }

        if (format.Superscript)
        {
            props.Append(
                new VerticalTextAlignment
                {
                    Val = VerticalPositionValues.Superscript
                });
        }
        else if (format.Subscript)
        {
            props.Append(
                new VerticalTextAlignment
                {
                    Val = VerticalPositionValues.Subscript
                });
        }

        if (format.RightToLeft)
        {
            props.Append(new RightToLeftText());
        }

        return props;
    }

    // Small PNG used as fallback for SVG images in older Word versions
    static byte[] fallbackPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAIAAAD91JpzAAAAEElEQVR4nGP4z8AARAwQCgAf7gP9i18U1AAAAABJRU5ErkJggg==");

    // Image relationship ids are rImage{n}, so a second conversion against the same document has
    // to carry on from the highest one already there. Restarting at 1 reused rImage1: the package
    // kept the first call's picture for both drawings and wrote the second as an orphan part.
    internal static int LastImageIndex(OpenXmlPart? main)
    {
        if (main == null)
        {
            return 0;
        }

        const string prefix = "rImage";
        var last = 0;
        foreach (var pair in main.Parts)
        {
            var id = pair.RelationshipId;
            if (!id.StartsWith(prefix, StringComparison.Ordinal))
            {
                continue;
            }

            // The svg half of an svg image is rImage{n}s.
            var digits = id.AsSpan(prefix.Length).TrimEnd('s');
            if (int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var index) &&
                index > last)
            {
                last = index;
            }
        }

        return last;
    }

    // The most drawings that may share one stored image. Past it the image is simply stored again.
    const int maxReuses = 1023;

    // Writes an image part under relationshipId, or returns the relationship of one this conversion
    // already wrote with the same content. The same picture is often used many times in a document
    // — a logo, an icon, a spacer — and each use wrote the bytes again: fifty uses of a 100 KB image
    // made a 5 MB file. A part can only be the target of one relationship from the same owner, so a
    // repeat shares the first one's relationship id rather than getting its own.
    //
    // drawingId is the wp:docPr id for the drawing, which has to be unique in the document. A newly
    // stored image uses its index, as before. A repeat cannot: the next conversion against the
    // same document carries on from the highest rImage{n}, which a repeat does not add to, so its
    // index would be handed out again. It takes an id from a range no index reaches, made from the
    // index of the part it reuses and how many times that part has been reused. Each conversion
    // writes its own parts, so those stay distinct from one conversion to the next.
    //
    // reuseBase is where that range starts. An svg takes a different one from a raster image,
    // because an svg and its fallback png are written under the same index.
    static string StoreImage(
        OpenXmlPart part,
        string contentType,
        byte[] bytes,
        int imageIndex,
        string relationshipId,
        Dictionary<string, StoredImage> stored,
        out uint drawingId,
        uint reuseBase = 0x40000000u)
    {
        var key = contentType + ":" + Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(bytes));
        if (stored.TryGetValue(key, out var existing) &&
            existing.Reuses < maxReuses)
        {
            existing.Reuses++;
            drawingId = reuseBase + (uint) (existing.Index % 0x80000) * 1024u + (uint) existing.Reuses;
            return existing.RelationshipId;
        }

        var imagePart = AddImagePart(part, contentType, relationshipId);
        using (var stream = new MemoryStream(bytes))
        {
            imagePart.FeedData(stream);
        }

        stored[key] = new(relationshipId, imageIndex);
        drawingId = (uint) imageIndex;
        return relationshipId;
    }

    // The sdk names a part from its content type, and has no name for webp: it would be stored as
    // image.bin. Given the extension as well, it is image.webp. That overload lives on each of the
    // parts an image can belong to rather than on their base.
    static ImagePart AddImagePart(OpenXmlPart part, string contentType, string relationshipId)
    {
        if (contentType != ImageFormat.Webp)
        {
            return part.AddNewPart<ImagePart>(contentType, relationshipId);
        }

        var webp = new PartTypeInfo(ImageFormat.Webp, ".webp");
        return part switch
        {
            MainDocumentPart main => main.AddImagePart(webp, relationshipId),
            HeaderPart header => header.AddImagePart(webp, relationshipId),
            FooterPart footer => footer.AddImagePart(webp, relationshipId),
            _ => part.AddNewPart<ImagePart>(contentType, relationshipId)
        };
    }

    internal static Run BuildImageRun(OpenXmlPart part, ImageData image, int imageIndex, Dictionary<string, StoredImage> stored)
    {
        // What the bytes are, not what they were declared as: see ImageFormat.
        var contentType = ImageFormat.Resolve(image.Bytes, image.ContentType);
        if (contentType == ImageFormat.Svg)
        {
            return BuildSvgImageRun(part, image, imageIndex, stored);
        }

        var relationshipId = StoreImage(part, contentType, image.Bytes, imageIndex, $"rImage{imageIndex}", stored, out var drawingId);

        var (widthPx, heightPx) = ImageSize.Resolve(image);
        var widthEmu = (long)widthPx * 9525;
        var heightEmu = (long)heightPx * 9525;

        var drawing = BuildImageDrawing(
            new()
            {
                Embed = relationshipId
            },
            widthEmu,
            heightEmu,
            image.Float,
            drawingId);

        var run = new Run();
        run.Append(drawing);
        return run;
    }

    static Run BuildSvgImageRun(OpenXmlPart part, ImageData image, int imageIndex, Dictionary<string, StoredImage> stored)
    {
        // Add PNG fallback for older Word versions. It is the same picture for every svg, so after
        // the first it is only ever the first one's relationship again.
        var pngRelId = StoreImage(part, "image/png", fallbackPng, imageIndex, $"rImage{imageIndex}", stored, out _);

        // Add SVG image part
        var svgRelId = StoreImage(part, "image/svg+xml", image.Bytes, imageIndex, $"rImage{imageIndex}s", stored, out var drawingId, 0x60000000u);

        var widthEmu = (long)(image.WidthPx ?? 100) * 9525;
        var heightEmu = (long)(image.HeightPx ?? 100) * 9525;

        // Blip references PNG fallback, with SVG extension for Word 2016+
        var blip = new A.Blip
        {
            Embed = pngRelId
        };
        var svgBlipElement = new OpenXmlUnknownElement("asvg", "svgBlip", "http://schemas.microsoft.com/office/drawing/2016/SVG/main");
        svgBlipElement.SetAttribute(new("r", "embed", "http://schemas.openxmlformats.org/officeDocument/2006/relationships", svgRelId));
        var ext = new OpenXmlUnknownElement("a", "ext", "http://schemas.openxmlformats.org/drawingml/2006/main");
        ext.SetAttribute(new("", "uri", "", "{96DAC541-7B7A-43D3-8B79-37D633B846F1}"));
        ext.Append(svgBlipElement);
        var extList = new OpenXmlUnknownElement("a", "extLst", "http://schemas.openxmlformats.org/drawingml/2006/main");
        extList.Append(ext);
        blip.Append(extList);

        var drawing = BuildImageDrawing(blip, widthEmu, heightEmu, image.Float, drawingId);

        var run = new Run();
        run.Append(drawing);
        return run;
    }

    // drawingId is the drawing's wp:docPr id, which has to be unique in the document — see
    // StoreImage for where it comes from.
    static Drawing BuildImageDrawing(A.Blip blip, long widthEmu, long heightEmu, FloatSide floatSide, uint drawingId)
    {
        var graphic = new A.Graphic(
            new A.GraphicData(
                new PIC.Picture(
                    new PIC.NonVisualPictureProperties(
                        new PIC.NonVisualDrawingProperties
                        {
                            Id = 0U,
                            Name = "Image"
                        },
                        new PIC.NonVisualPictureDrawingProperties()),
                    new PIC.BlipFill(
                        blip,
                        new A.Stretch(new A.FillRectangle())),
                    new PIC.ShapeProperties(
                        new A.Transform2D(
                            new A.Offset
                            {
                                X = 0,
                                Y = 0
                            },
                            new A.Extents
                            {
                                Cx = widthEmu,
                                Cy = heightEmu
                            }),
                        new A.PresetGeometry(new A.AdjustValueList())
                        {
                            Preset = A.ShapeTypeValues.Rectangle
                        })))
            {
                Uri = "http://schemas.openxmlformats.org/drawingml/2006/picture"
            });

        if (floatSide == FloatSide.None)
        {
            return new(
                new DW.Inline(
                    new DW.Extent
                    {
                        Cx = widthEmu,
                        Cy = heightEmu
                    },
                    new DW.DocProperties
                    {
                        Id = drawingId,
                        Name = "Image"
                    },
                    graphic)
                {
                    DistanceFromTop = 0U,
                    DistanceFromBottom = 0U,
                    DistanceFromLeft = 0U,
                    DistanceFromRight = 0U
                });
        }

        var alignment = floatSide == FloatSide.Left ? "left" : "right";
        return new(
            new DW.Anchor(
                new DW.SimplePosition
                {
                    X = 0L,
                    Y = 0L
                },
                new DW.HorizontalPosition(
                    new DW.HorizontalAlignment(alignment))
                {
                    RelativeFrom = DW.HorizontalRelativePositionValues.Margin
                },
                new DW.VerticalPosition(
                    new DW.PositionOffset("0"))
                {
                    RelativeFrom = DW.VerticalRelativePositionValues.Paragraph
                },
                new DW.Extent
                {
                    Cx = widthEmu,
                    Cy = heightEmu
                },
                new DW.EffectExtent
                {
                    LeftEdge = 0L,
                    TopEdge = 0L,
                    RightEdge = 0L,
                    BottomEdge = 0L
                },
                new DW.WrapSquare
                {
                    WrapText = DW.WrapTextValues.BothSides
                },
                new DW.DocProperties
                {
                    Id = drawingId,
                    Name = "Image"
                },
                new DW.NonVisualGraphicFrameDrawingProperties(),
                graphic)
            {
                DistanceFromTop = 0U,
                DistanceFromBottom = 0U,
                DistanceFromLeft = 114300U,
                DistanceFromRight = 114300U,
                SimplePos = false,
                RelativeHeight = 0U,
                BehindDoc = false,
                Locked = false,
                LayoutInCell = true,
                AllowOverlap = true
            });
    }
}
