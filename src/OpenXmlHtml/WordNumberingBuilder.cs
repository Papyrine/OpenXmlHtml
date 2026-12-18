static class WordNumberingBuilder
{
    static string[] levelIndents = ["480", "960", "1440", "1920", "2400", "2880", "3360", "3840", "4320"];

    // Where the text of an item at this level starts, which is where its later paragraphs go.
    internal static int LevelIndent(int level) =>
        int.Parse(levelIndents[level], CultureInfo.InvariantCulture);

    internal static NumberingDefinitionsPart EnsureNumberingPart(MainDocumentPart main)
    {
        var part = main.NumberingDefinitionsPart;
        if (part != null)
        {
            return part;
        }

        // Use an explicit, deterministic relationship id (matching the rImage{n} convention) so the
        // output is byte-reproducible. AddNewPart's default generates a random id, which breaks
        // deterministic packaging for consumers relying on reproducible output.
        part = main.AddNewPart<NumberingDefinitionsPart>(PartRelationshipId.Next(main, "rNumbering"));
        part.Numbering = new();
        return part;
    }

    internal static int GetNextId(Numbering numbering)
    {
        var maxId = 0;
        foreach (var abs in numbering.Elements<AbstractNum>())
        {
            if (abs.AbstractNumberId?.Value is { } id && id > maxId)
            {
                maxId = id;
            }
        }

        foreach (var num in numbering.Elements<NumberingInstance>())
        {
            if (num.NumberID?.Value is { } id && id > maxId)
            {
                maxId = id;
            }
        }

        return maxId + 1;
    }

    static (string Glyph, string Font)[] bullets =
    [
        ("\uF0B7", "Symbol"),
        ("o", "Courier New"),
        ("\uF0A7", "Wingdings")
    ];

    internal static int CreateBulletAbstractNum(Numbering numbering, int abstractNumId)
    {
        var abstractNum = new AbstractNum
        {
            AbstractNumberId = abstractNumId
        };
        abstractNum.AppendChild(
            new MultiLevelType
            {
                Val = MultiLevelValues.HybridMultilevel
            });
        for (var i = 0; i < 9; i++)
        {
            var bullet = bullets[i % bullets.Length];
            var level = new Level(
                new StartNumberingValue
                {
                    Val = 1
                },
                new NumberingFormat
                {
                    Val = NumberFormatValues.Bullet
                },
                new LevelText
                {
                    Val = bullet.Glyph
                },
                new LevelJustification
                {
                    Val = LevelJustificationValues.Left
                },
                new ParagraphProperties(
                    new Indentation
                    {
                        Left = levelIndents[i],
                        Hanging = "240"
                    }),
                new NumberingSymbolRunProperties(
                    new RunFonts
                    {
                        Ascii = bullet.Font,
                        HighAnsi = bullet.Font
                    }))
            {
                LevelIndex = i
            };
            abstractNum.AppendChild(level);
        }

        InsertAbstractNum(numbering, abstractNum);
        return abstractNumId;
    }

    internal static int CreateOrderedAbstractNum(Numbering numbering, int abstractNumId, NumberFormatValues format)
    {
        var abstractNum = new AbstractNum
        {
            AbstractNumberId = abstractNumId
        };
        abstractNum.AppendChild(
            new MultiLevelType
            {
                Val = MultiLevelValues.HybridMultilevel
            });

        var suffix = format == NumberFormatValues.Decimal ? "." : ")";
        for (var i = 0; i < 9; i++)
        {
            var level = new Level(
                new StartNumberingValue
                {
                    Val = 1
                },
                new NumberingFormat
                {
                    Val = format
                },
                new LevelText
                {
                    Val = $"%{i + 1}{suffix}"
                },
                new LevelJustification
                {
                    Val = LevelJustificationValues.Left
                },
                new ParagraphProperties(
                    new Indentation
                    {
                        Left = levelIndents[i],
                        Hanging = "240"
                    }))
            {
                LevelIndex = i
            };
            abstractNum.AppendChild(level);
        }

        InsertAbstractNum(numbering, abstractNum);
        return abstractNumId;
    }

    // level is the list level the instance's paragraphs sit at, which is the one a start override
    // has to name. A nested list is at level 1 or deeper, and with the override always written for
    // level 0 its start attribute changed a level nothing in it used.
    internal static int AddNumberingInstance(Numbering numbering, int numId, int abstractNumId, int? startOverride = null, int level = 0)
    {
        var instance = new NumberingInstance(
            new AbstractNumId
            {
                Val = abstractNumId
            })
        {
            NumberID = numId
        };

        if (startOverride != null)
        {
            instance.AppendChild(
                new LevelOverride(
                    new StartOverrideNumberingValue
                    {
                        Val = startOverride.Value
                    })
                {
                    LevelIndex = level
                });
        }

        AppendInSequence(numbering, instance);
        return numId;
    }

    internal static NumberFormatValues ParseListStyleType(string? type, string? cssListStyle, bool isOrdered)
    {
        var val = (cssListStyle ?? type).AsSpan().Trim();
        if (val.Equals("a", StringComparison.Ordinal) ||
            val.Equals("lower-alpha", StringComparison.OrdinalIgnoreCase) ||
            val.Equals("lower-latin", StringComparison.OrdinalIgnoreCase))
        {
            return NumberFormatValues.LowerLetter;
        }

        if (val.Equals("A", StringComparison.Ordinal) ||
            val.Equals("upper-alpha", StringComparison.OrdinalIgnoreCase) ||
            val.Equals("upper-latin", StringComparison.OrdinalIgnoreCase))
        {
            return NumberFormatValues.UpperLetter;
        }

        if (val.Equals("i", StringComparison.Ordinal) ||
            val.Equals("lower-roman", StringComparison.OrdinalIgnoreCase))
        {
            return NumberFormatValues.LowerRoman;
        }

        if (val.Equals("I", StringComparison.Ordinal) ||
            val.Equals("upper-roman", StringComparison.OrdinalIgnoreCase))
        {
            return NumberFormatValues.UpperRoman;
        }

        if (val.Equals("1", StringComparison.Ordinal) ||
            val.Equals("decimal", StringComparison.OrdinalIgnoreCase))
        {
            return NumberFormatValues.Decimal;
        }

        if (isOrdered)
        {
            return NumberFormatValues.Decimal;
        }

        return NumberFormatValues.Bullet;
    }

    static void InsertAbstractNum(Numbering numbering, AbstractNum abstractNum)
    {
        var firstInstance = numbering.GetFirstChild<NumberingInstance>();
        if (firstInstance != null)
        {
            numbering.InsertBefore(abstractNum, firstInstance);
            return;
        }

        AppendInSequence(numbering, abstractNum);
    }

    // The last definition or instance, which is what a new instance is added after.
    internal static OpenXmlElement? LastInSequence(Numbering numbering)
    {
        var last = numbering.LastChild;
        if (last is NumberingIdMacAtCleanup)
        {
            return last.PreviousSibling();
        }

        return last;
    }

    // w:numbering is a sequence: every w:numPicBullet, then every w:abstractNum, then every w:num,
    // then w:numIdMacAtCleanup, which a numbering part saved by Word for Mac ends with. Whatever is
    // added last among the definitions or the instances still goes in ahead of that element.
    static void AppendInSequence(Numbering numbering, OpenXmlElement element)
    {
        if (numbering.LastChild is NumberingIdMacAtCleanup cleanup)
        {
            numbering.InsertBefore(element, cleanup);
            return;
        }

        numbering.AppendChild(element);
    }
}
