using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text;
using System.Globalization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Soenneker.AdaptiveCards.Dtos;
using Soenneker.AdaptiveCards.Dtos.Models;
using Soenneker.AdaptiveCards.Util.Abstract;
using Soenneker.Utils.Json;

namespace Soenneker.AdaptiveCards.Util;

public sealed class AdaptiveCardsUtil : IAdaptiveCardsUtil
{
    private static readonly SchemaJsonContext _compact = new(new JsonSerializerOptions());
    private static readonly SchemaJsonContext _indented = new(new JsonSerializerOptions { WriteIndented = true });

    // These schema variants wrap immutable enum values. Each card still owns its mutable elements.
    private static readonly Spacing _headerSpacing = Spacing.FromVariant1(SpacingVariant1.ExtraLarge);
    private static readonly Spacing _footerSpacing = Spacing.FromVariant1(SpacingVariant1.Small);
    private static readonly FontWeight _bold = FontWeight.FromVariant1(FontWeightVariant1.Bolder);
    private static readonly FontSize _small = FontSize.FromVariant1(FontSizeVariant1.Small);
    private static readonly FontSize _medium = FontSize.FromVariant1(FontSizeVariant1.Medium);

    private readonly ILogger<AdaptiveCardsUtil>? _logger;
    private readonly string? _environment;
    private readonly string? _projectName;
    private readonly int _footerSize;
    private static readonly JsonElement _msTeams = CreateTeamsProperties();
    private const int _maxTextBytes = 27 * 1024;
    private const int _truncateChars = 5000;

    public AdaptiveCardsUtil(ILogger<AdaptiveCardsUtil>? logger = null, IConfiguration? config = null)
    {
        _logger = logger;
        _environment = config?["Environment"];
        _projectName = config?["ProjectName"];
        _footerSize = 2 + (string.IsNullOrEmpty(_environment) ? 0 : 1) + (string.IsNullOrEmpty(_projectName) ? 0 : 1);
    }

    public AdaptiveCard Create(string version = "1.5")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(version);
        return new AdaptiveCard
        {
            Type = AdaptiveCardType.AdaptiveCard,
            Schema = "https://adaptivecards.io/schemas/adaptive-card.json",
            Version = version,
            Body = new List<ImplementationsOfElement>(),
            Actions = new List<ImplementationsOfAction>()
        };
    }

    public AdaptiveCard Build(string title, string? summary = null, IReadOnlyDictionary<string, string?>? facts = null,
        Exception? exception = null, string? additionalBody = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        AdaptiveCard card = CreateTeamsCard();
        card.Body.Value.EnsureCapacity(1 + _footerSize + (string.IsNullOrEmpty(summary) ? 0 : 1) + (facts is { Count: > 0 } ? 1 : 0)
            + (exception is null ? 0 : 1) + (string.IsNullOrEmpty(additionalBody) ? 0 : 1));
        AddHeader(card, title, summary);

        if (facts is { Count: > 0 })
        {
            List<Fact>? values = null;
            if (facts.GetType() == typeof(Dictionary<string, string?>))
            {
                foreach ((string name, string? value) in (Dictionary<string, string?>)facts)
                    AddFact(name, value);
            }
            else
            {
                foreach ((string name, string? value) in facts)
                    AddFact(name, value);
            }

            void AddFact(string name, string? value)
            {
                if (!string.IsNullOrEmpty(value))
                    (values ??= new List<Fact>(facts.Count)).Add(new Fact { Title = name, Value = value });
            }

            if (values is not null)
                card.Body.Value.Add(ImplementationsOfElement.FromVariant4(new FactSet { Type = FactSetType.FactSet, Facts = values }));
        }

        AddTextBlock(card, exception?.ToString());
        AddTextBlock(card, additionalBody);
        AddFooter(card);
        return card;
    }

    public AdaptiveCard BuildTable<T>(string title, IReadOnlyList<T> items, IReadOnlyList<AdaptiveCardColumn<T>> columns,
        string? summary = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(columns);
        if (columns.Count == 0)
            throw new ArgumentException("At least one column is required.", nameof(columns));

        for (int i = 0; i < columns.Count; i++)
            ArgumentNullException.ThrowIfNull(columns[i], "column");

        AdaptiveCard card = CreateTeamsCard();
        card.Body.Value.EnsureCapacity(items.Count + _footerSize + (string.IsNullOrEmpty(summary) ? 2 : 3));
        AddHeader(card, title, summary);
        var header = new ColumnSet
        {
            Type = ColumnSetType.ColumnSet,
            Spacing = _headerSpacing,
            Columns = new List<Column>(columns.Count)
        };
        for (int i = 0; i < columns.Count; i++)
            header.Columns.Value.Add(CreateColumn(columns[i].Title, true));
        card.Body.Value.Add(ImplementationsOfElement.FromVariant2(header));

        for (int index = 0; index < items.Count; index++)
        {
            T item = items[index];
            var row = new ColumnSet { Type = ColumnSetType.ColumnSet, Columns = new List<Column>(columns.Count) };
            for (int i = 0; i < columns.Count; i++)
                row.Columns.Value.Add(CreateColumn(columns[i].ValueSelector(item) ?? string.Empty, false));
            card.Body.Value.Add(ImplementationsOfElement.FromVariant2(row));
        }

        AddFooter(card);
        return card;
    }

    private static JsonElement CreateTeamsProperties()
    {
        return JsonElement.Parse("""{"width":"Full"}"""u8);
    }

    private AdaptiveCard CreateTeamsCard()
    {
        AdaptiveCard card = Create("1.2");
        card.AdditionalProperties = new Dictionary<string, JsonElement> { ["msteams"] = _msTeams };
        return card;
    }

    private static TextBlock CreateText(string text, FontSize? size = null) => new()
    {
        Type = TextBlockType.TextBlock,
        Text = text,
        Size = size ?? _small,
        Wrap = true
    };

    private static void AddHeader(AdaptiveCard card, string title, string? summary)
    {
        TextBlock heading = CreateText(title, _medium);
        heading.Weight = _bold;
        card.Body.Value.Add(ImplementationsOfElement.FromVariant16(heading));
        if (!string.IsNullOrEmpty(summary))
            card.Body.Value.Add(ImplementationsOfElement.FromVariant16(CreateText(summary)));
    }

    private static Column CreateColumn(string text, bool header)
    {
        var block = new TextBlock { Type = TextBlockType.TextBlock, Text = text, Wrap = true };
        if (header)
            block.Weight = _bold;
        return new Column { Type = ColumnType.Column, Items = new List<ImplementationsOfElement>(1) { ImplementationsOfElement.FromVariant16(block) } };
    }

    private void AddTextBlock(AdaptiveCard card, string? content)
    {
        if (string.IsNullOrEmpty(content))
            return;

        if (content.Length > _maxTextBytes || (content.Length > _maxTextBytes / 3 && Encoding.UTF8.GetByteCount(content) > _maxTextBytes))
        {
            _logger?.LogError("Truncating large text block for MS Teams. Content length: {Length} chars", content.Length);
            int length = Math.Min(_truncateChars, content.Length);
            if (char.IsHighSurrogate(content[length - 1]) && length < content.Length && char.IsLowSurrogate(content[length]))
                length--;
            content = content[..length];
        }

        card.Body.Value.Add(ImplementationsOfElement.FromVariant16(CreateText(content)));
    }

    private void AddFooter(AdaptiveCard card)
    {
        AddFooterText(card, _environment);
        AddFooterText(card, _projectName);
        try
        {
            AddFooterText(card, Environment.MachineName);
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Error retrieving machine name");
        }

        TimeZoneInfo eastern = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        DateTimeOffset timestamp = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, eastern);
        string format = eastern.IsDaylightSavingTime(timestamp) ? "MM/dd/yyyy hh:mm:ss tt 'EDT'" : "MM/dd/yyyy hh:mm:ss tt 'EST'";
        AddFooterText(card, timestamp.ToString(format, CultureInfo.InvariantCulture));
    }

    private static void AddFooterText(AdaptiveCard card, string? text)
    {
        if (string.IsNullOrEmpty(text))
            return;
        TextBlock block = CreateText(text);
        block.IsSubtle = true;
        block.Spacing = _footerSpacing;
        card.Body.Value.Add(ImplementationsOfElement.FromVariant16(block));
    }

    public string Serialize(AdaptiveCard card, bool writeIndented = false)
    {
        ArgumentNullException.ThrowIfNull(card);
        return JsonUtil.Serialize(card, (writeIndented ? _indented : _compact).AdaptiveCard);
    }

    public AdaptiveCard Deserialize(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        // The generated enum converter validates the value. The schema permits omission, but this API requires it.
        AdaptiveCard? card = JsonSerializer.Deserialize(json, _compact.AdaptiveCard);
        if (card is null || !card.Type.IsDefined || card.Type.Value != AdaptiveCardType.AdaptiveCard)
            throw new JsonException("The root type must be AdaptiveCard.");

        return card;
    }
}
