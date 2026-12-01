using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using QuestPatcher.Core.ModBrowser.Models;
using QuestPatcher.Core.Utils;
using Serilog;

namespace QuestPatcher.Core.ModBrowser;

internal class ExternalModLoader(string url)
    : SharableLoading<IDictionary<string, IDictionary<string, ExternalMod>>>
{
    private readonly HttpClient _httpClient = WebUtils.HttpClient;

    public IDictionary<string, IDictionary<string, ExternalMod>>? Mods => Data;

    public Task<IDictionary<string, IDictionary<string, ExternalMod>>> GetAvailableMods(CancellationToken cToken)
    {
        return GetOrLoadAsync(false, cToken);
    }

    protected override async Task<IDictionary<string, IDictionary<string, ExternalMod>>> LoadAsync(
        CancellationToken cToken)
    {
        // id -> version -> mod
        var modsRaw =
            await _httpClient.GetFromJsonAsync<Dictionary<string, Dictionary<string, JsonElement>>>(url, cToken);

        var mods = new Dictionary<string, IDictionary<string, ExternalMod>>(modsRaw!.Count);
        foreach (var (id, rawVersions) in modsRaw)
        {
            // Deserialize entries one by one, so one invalid entry doesn't break the whole thing
            var versions = rawVersions
                .Select(pair => ParseExternalMod(id, pair.Key, pair.Value))
                .OfType<ExternalMod>()
                .DistinctBy(mod => mod.VersionString)
                .ToFrozenDictionary(mod => mod.VersionString, mod => mod);
            if (versions.Count == 0)
            {
                Log.Warning("Skipping external mod {Id}: no valid versions found", id);
                continue;
            }

            mods[id] = versions;
        }

        var frozen = mods.ToFrozenDictionary();
        cToken.ThrowIfCancellationRequested();
        Log.Debug("Loaded {ModCount} available mods from {Url}", frozen.Count, url);
        return frozen;
    }

    /// <summary>
    ///     Deserialize an external mod.
    /// </summary>
    /// <returns>The deserialize external mod, or null if it is invalid</returns>
    private static ExternalMod? ParseExternalMod(string id, string version, JsonElement element)
    {
        try
        {
            var mod = element.Deserialize<ExternalMod>(JsonSerializerOptions.Web);
            if (mod is { Version: not null })
            {
                return mod;
            }

            Log.Warning("Skipping external mod {Id}@{Version}: missing version", id, version);
        }
        catch (Exception e)
        {
            Log.Warning(e, "Failed to deserialize external mod {Id}@{Version}: {Message}", id, version, e.Message);
        }

        return null;
    }
}
