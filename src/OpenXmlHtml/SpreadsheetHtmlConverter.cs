using DocumentFormat.OpenXml.Spreadsheet;

namespace OpenXmlHtml;

/// <summary>
/// Converts HTML to OpenXml Spreadsheet InlineString elements for use in xlsx cells.
/// </summary>
public static class SpreadsheetHtmlConverter
{
    /// <summary>
    /// Converts an HTML string to an InlineString containing formatted Run elements.
    /// </summary>
    public static InlineString ToInlineString(string html) =>
        ToInlineString(HtmlSegmentParser.Parse(html, null, false));

    /// <summary>
    /// Sets the value of a spreadsheet cell from HTML content.
    /// </summary>
    public static void SetCellHtml(SpreadsheetCell cell, string html)
    {
        cell.DataType = CellValues.InlineString;
        cell.InlineString = ToInlineString(html);
    }

    /// <summary>
    /// Sets the value of a spreadsheet cell from HTML content, applying wrap text and hyperlinks.
    /// </summary>
    public static void SetCellHtml(SpreadsheetCell cell, string html, WorksheetPart worksheetPart)
    {
        var segments = HtmlSegmentParser.Parse(html, null, false);
        cell.DataType = CellValues.InlineString;
        cell.InlineString = ToInlineString(segments);

        var workbookPart = ((SpreadsheetDocument)worksheetPart.OpenXmlPackage).WorkbookPart!;

        if (HasNewlines(cell.InlineString))
        {
            cell.StyleIndex = EnsureWrapTextStyle(workbookPart, cell.StyleIndex?.Value);
        }

        var link = GetSingleLink(segments);
        if (link != null && cell.CellReference?.Value != null)
        {
            ApplyHyperlink(worksheetPart, cell.CellReference!, link.Value);
        }
    }

    /// <summary>
    /// Converts an HTML string to an InlineString, with settings controlling remote image resolution.
    /// </summary>
    public static InlineString ToInlineString(string html, HtmlConvertSettings settings) =>
        ToInlineString(HtmlSegmentParser.Parse(html, settings, false));

    /// <summary>
    /// Sets the value of a spreadsheet cell from HTML content, with settings controlling remote image resolution.
    /// </summary>
    public static void SetCellHtml(SpreadsheetCell cell, string html, HtmlConvertSettings settings)
    {
        cell.DataType = CellValues.InlineString;
        cell.InlineString = ToInlineString(html, settings);
    }

    /// <summary>
    /// Sets the value of a spreadsheet cell from HTML content, with settings controlling remote image resolution, applying wrap text and hyperlinks.
    /// </summary>
    public static void SetCellHtml(SpreadsheetCell cell, string html, WorksheetPart worksheetPart, HtmlConvertSettings settings)
    {
        var segments = HtmlSegmentParser.Parse(html, settings, false);
        cell.DataType = CellValues.InlineString;
        cell.InlineString = ToInlineString(segments);

        var workbookPart = ((SpreadsheetDocument)worksheetPart.OpenXmlPackage).WorkbookPart!;

        if (HasNewlines(cell.InlineString))
        {
            cell.StyleIndex = EnsureWrapTextStyle(workbookPart, cell.StyleIndex?.Value);
        }

        var link = GetSingleLink(segments);
        if (link != null && cell.CellReference?.Value != null)
        {
            ApplyHyperlink(worksheetPart, cell.CellReference!, link.Value);
        }
    }

    static InlineString ToInlineString(List<TextSegment> segments)
    {
        var inlineString = new InlineString();

        foreach (var segment in segments)
        {
            // A cell cannot hold an image, so its alt text stands in for it.
            var text = segment.Text;
            if (segment.Format.Image is { } image)
            {
                if (string.IsNullOrEmpty(image.AltText))
                {
                    continue;
                }

                // ReSharper disable once RedundantSuppressNullableWarningExpression
                text = image.AltText!;
            }

            var run = new SpreadsheetRun();

            if (segment.Format.HasFormatting)
            {
                run.AppendChild(BuildSpreadsheetRunProperties(segment.Format));
            }

            run.AppendChild(
                new SpreadsheetText(WXmlChars.Strip(text))
                {
                    Space = SpaceProcessingModeValues.Preserve
                });
            inlineString.AppendChild(run);
        }

        return inlineString;
    }

    readonly record struct LinkInfo(string Url, string? Title, string Display);

    static LinkInfo? GetSingleLink(List<TextSegment> segments)
    {
        string? url = null;
        string? title = null;
        var display = new StringBuilder();
        foreach (var segment in segments)
        {
            if (segment.Format.LinkUrl == null)
            {
                continue;
            }

            if (url != null &&
                url != segment.Format.LinkUrl)
            {
                return null;
            }

            url = segment.Format.LinkUrl;
            title ??= segment.Format.LinkTitle;
            display.Append(segment.Text);
        }

        if (url == null)
        {
            return null;
        }

        return new(url, string.IsNullOrEmpty(title) ? null : title, display.ToString());
    }

    static void ApplyHyperlink(WorksheetPart worksheetPart, string cellReference, LinkInfo link)
    {
        if (!LinkTarget.TryParseAbsolute(link.Url, out var uri))
        {
            return;
        }

        var relationship = worksheetPart.AddHyperlinkRelationship(uri, true, PartRelationshipId.Next(worksheetPart, "rLink"));

        var worksheet = worksheetPart.Worksheet!;
        var hyperlinks = worksheet.GetFirstChild<Hyperlinks>();
        if (hyperlinks == null)
        {
            hyperlinks = new();
            InsertHyperlinks(worksheet, hyperlinks);
        }

        var hyperlink = new DocumentFormat.OpenXml.Spreadsheet.Hyperlink
        {
            Reference = cellReference,
            Id = relationship.Id,
            Display = link.Display
        };
        if (link.Title != null)
        {
            hyperlink.Tooltip = link.Title;
        }

        hyperlinks.AppendChild(hyperlink);
    }

    // CT_Worksheet fixes the order of its children, and hyperlinks comes well after sheetData: merged
    // cells, an auto filter, conditional formatting and data validations all sit between the two.
    // Put straight after sheetData it landed ahead of any of those the sheet had, and Excel does not
    // repair a worksheet whose children are out of order — it reports the workbook as damaged.
    static void InsertHyperlinks(Worksheet worksheet, Hyperlinks hyperlinks)
    {
        var last = worksheet.ChildElements.LastOrDefault(PrecedesHyperlinks);
        if (last == null)
        {
            worksheet.InsertAt(hyperlinks, 0);
            return;
        }

        worksheet.InsertAfter(hyperlinks, last);
    }

    static bool PrecedesHyperlinks(OpenXmlElement element) =>
        element is SheetProperties or
            SheetDimension or
            SheetViews or
            SheetFormatProperties or
            DocumentFormat.OpenXml.Spreadsheet.Columns or
            SheetData or
            SheetCalculationProperties or
            SheetProtection or
            ProtectedRanges or
            Scenarios or
            AutoFilter or
            SortState or
            DataConsolidate or
            CustomSheetViews or
            MergeCells or
            PhoneticProperties or
            ConditionalFormatting or
            DataValidations;

    static bool HasNewlines(InlineString inlineString)
    {
        foreach (var text in inlineString.Descendants<SpreadsheetText>())
        {
            if (text.Text.Contains('\n'))
            {
                return true;
            }
        }

        return false;
    }

    // The cell format the cell already has, with wrapping turned on. Taking the first format in the
    // sheet that happened to wrap gave a multi-line cell whatever else that format carried, a bold
    // header's font and fill included, and assigning it threw away the cell's own number format and
    // borders.
    static uint EnsureWrapTextStyle(WorkbookPart workbookPart, uint? current)
    {
        var stylesPart = workbookPart.WorkbookStylesPart
                         ?? workbookPart.AddNewPart<WorkbookStylesPart>();

        var stylesheet = stylesPart.Stylesheet;
        if (stylesheet == null)
        {
            stylesheet = new();
            stylesPart.Stylesheet = stylesheet;
        }

        stylesheet.Fonts ??=
            new(new DocumentFormat.OpenXml.Spreadsheet.Font())
            {
                Count = 1
            };
        stylesheet.Fills ??=
            new(
                new Fill(
                    new PatternFill
                    {
                        PatternType = PatternValues.None
                    }),
                new Fill(
                    new PatternFill
                    {
                        PatternType = PatternValues.Gray125
                    })
            )
            {
                Count = 2
            };
        stylesheet.Borders ??=
            new(
                new DocumentFormat.OpenXml.Spreadsheet.Border())
            {
                Count = 1
            };
        stylesheet.CellFormats ??=
            new(new CellFormat())
            {
                Count = 1
            };

        var formats = stylesheet.CellFormats.Elements<CellFormat>().ToList();

        var wrapped = new CellFormat();
        if (current is { } currentIndex &&
            currentIndex < formats.Count)
        {
            wrapped = (CellFormat)formats[(int)currentIndex].CloneNode(true);
        }

        wrapped.Alignment ??= new();
        wrapped.Alignment.WrapText = true;
        wrapped.ApplyAlignment = true;

        // Compared as elements rather than as OuterXml, which serialised every format in the sheet on
        // every multi-line cell. The comparer stops at the first difference. The stylesheet belongs to
        // the caller and can change between calls, so nothing is cached across them.
        for (var index = 0; index < formats.Count; index++)
        {
            if (SameFormat(formats[index], wrapped))
            {
                return (uint)index;
            }
        }

        stylesheet.CellFormats.AppendChild(wrapped);
        stylesheet.CellFormats.Count = (uint)formats.Count + 1;
        return (uint)formats.Count;
    }

    // A prefix says nothing about a format, and the wrapped format is not in the stylesheet yet.
    static IEqualityComparer<OpenXmlElement> formatComparer =
        OpenXmlElementComparers.Create(new() { SkipPrefixComparison = true });

    // DocumentFormat.OpenXml 3.5.1's comparer throws for an attribute value that does not parse, and
    // takes unknown elements (an extension list's contents can be) as equal whatever their name or
    // text (dotnet/Open-XML-SDK#2179), so those are compared by markup instead.
    static bool SameFormat(CellFormat first, CellFormat second)
    {
        if (HasUnknown(first) || HasUnknown(second))
        {
            return first.OuterXml == second.OuterXml;
        }

        try
        {
            return formatComparer.Equals(first, second);
        }
        catch (Exception exception) when (exception is FormatException or OverflowException)
        {
            return first.OuterXml == second.OuterXml;
        }
    }

    static bool HasUnknown(OpenXmlElement element) =>
        element.Descendants<OpenXmlUnknownElement>().Any();

    static SpreadsheetRunProperties BuildSpreadsheetRunProperties(in FormatState format)
    {
        var props = new SpreadsheetRunProperties();

        // Excel has no paragraph-style inheritance to override, so an explicit-off (Bold == false)
        // is indistinguishable from unset here and emits nothing.
        if (format.Bold == true)
        {
            props.AppendChild(new SpreadsheetBold());
        }

        if (format.Italic == true)
        {
            props.AppendChild(new SpreadsheetItalic());
        }

        if (format.UnderlineStyle != null)
        {
            props.AppendChild(new SpreadsheetUnderline());
        }

        if (format.Strikethrough)
        {
            props.AppendChild(new SpreadsheetStrike());
        }

        if (format.Color != null)
        {
            props.AppendChild(
                new SpreadsheetColor
                {
                    Rgb = string.Concat("FF", format.Color)
                });
        }

        if (format.FontSizePt != null)
        {
            props.AppendChild(
                new SpreadsheetFontSize
                {
                    Val = format.FontSizePt.Value
                });
        }

        if (format.FontFamily != null)
        {
            props.AppendChild(
                new SpreadsheetRunFont
                {
                    Val = format.FontFamily
                });
        }

        if (format.Superscript)
        {
            props.AppendChild(
                new DocumentFormat.OpenXml.Spreadsheet.VerticalTextAlignment
                {
                    Val = VerticalAlignmentRunValues.Superscript
                });
        }
        else if (format.Subscript)
        {
            props.AppendChild(
                new DocumentFormat.OpenXml.Spreadsheet.VerticalTextAlignment
                {
                    Val = VerticalAlignmentRunValues.Subscript
                });
        }

        return props;
    }
}
