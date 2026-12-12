using System.Globalization;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.EventEmitters;
using YamlDotNet.Serialization.NamingConventions;

namespace CalendarPadding.Settings;

internal static class SettingsWriter
{
    private static readonly ISerializer Serializer = new StaticSerializerBuilder(new SettingsYamlContext())
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .ConfigureDefaultValuesHandling(DefaultValuesHandling.OmitNull)
        .WithEventEmitter(next => new QuotingEventEmitter(next))
        .Build();

    // Writes the header line, then the document's keys in declaration order without null values.
    public static string ToYaml(SettingsDocument doc)
    {
        using var writer = new StringWriter(CultureInfo.InvariantCulture) { NewLine = Constants.SettingsNewLine };
        writer.Write(Constants.SettingsWriterHeader);
        writer.Write(Constants.SettingsNewLine);
        var settings = new EmitterSettings(
            Constants.SettingsIndent,
            Constants.SettingsLineWidth,
            isCanonical: false,
            Constants.SettingsMaxSimpleKeyLength,
            skipAnchorName: false,
            indentSequences: true,
            newLine: Constants.SettingsNewLine);
        Serializer.Serialize(new Emitter(writer, settings), doc, typeof(SettingsDocument));
        return writer.ToString();
    }

    // True unless the text reads back as the same string when written without quotes: it starts with a letter,
    // uses only letters, digits and a few safe symbols, doesn't end in a space and isn't a YAML keyword such as yes or null.
    public static bool NeedsQuotes(string text) =>
        text.Length == 0
        || !char.IsLetter(text[0])
        || text[^1] == ' '
        || text.Any(c => !char.IsLetterOrDigit(c) && !Constants.SettingsPlainSymbols.Contains(c))
        || Constants.SettingsYamlKeywords.Contains(text, StringComparer.OrdinalIgnoreCase);

    // Double-quotes strings that need it, writes other strings plain, and writes lists of words on one line.
    private sealed class QuotingEventEmitter(IEventEmitter next) : ChainedEventEmitter(next)
    {
        public override void Emit(ScalarEventInfo eventInfo, IEmitter emitter)
        {
            if (eventInfo.Source.Value is string text)
            {
                eventInfo.Style = NeedsQuotes(text) ? ScalarStyle.DoubleQuoted : ScalarStyle.Plain;
            }
            base.Emit(eventInfo, emitter);
        }

        public override void Emit(SequenceStartEventInfo eventInfo, IEmitter emitter)
        {
            if (eventInfo.Source.Type == typeof(List<string>))
            {
                eventInfo.Style = SequenceStyle.Flow;
            }
            base.Emit(eventInfo, emitter);
        }
    }
}
