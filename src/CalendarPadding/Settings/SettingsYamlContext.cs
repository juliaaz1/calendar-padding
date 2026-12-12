using YamlDotNet.Serialization;

namespace CalendarPadding.Settings;

[YamlStaticContext]
[YamlSerializable(typeof(SettingsDocument))]
[YamlSerializable(typeof(DailyLimitDto))]
[YamlSerializable(typeof(KeepFreeDto))]
[YamlSerializable(typeof(CountWhenDto))]
[YamlSerializable(typeof(DefaultPaddingDto))]
[YamlSerializable(typeof(RuleDto))]
[YamlSerializable(typeof(ExtraCalendarDto))]
[YamlSerializable(typeof(ConnectionDto))]
internal sealed partial class SettingsYamlContext : StaticContext
{
}
