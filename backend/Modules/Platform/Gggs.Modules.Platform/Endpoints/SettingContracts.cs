namespace Gggs.Modules.Platform.Endpoints;

public sealed record SettingItem(string Module, string Key, string ValueJson);

public sealed record UpsertSettingBody(string ValueJson);
