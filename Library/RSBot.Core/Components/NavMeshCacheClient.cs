using System;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using RSBot.Core;
using RSBot.NavMeshApi;

namespace RSBot.Core.Components
{
    internal static class NavMeshCacheClient
    {
        private const string ManagerAddress = "http://127.0.0.1:1337/";
        private static readonly HttpClient Client = new()
        {
            BaseAddress = new Uri(ManagerAddress),
            Timeout = TimeSpan.FromSeconds(120),
        };
        private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

        public static bool Ensure(string profile, NavMeshCacheMiss miss)
        {
            if (string.IsNullOrWhiteSpace(profile) || miss == null)
                return false;
            try
            {
                var payload = JsonSerializer.SerializeToUtf8Bytes(
                    new
                    {
                        profile,
                        kind = miss.Kind switch
                        {
                            NavMeshCacheResourceKind.Terrain => "terrain",
                            NavMeshCacheResourceKind.Dungeon => "dungeon",
                            NavMeshCacheResourceKind.ObjectIndex => "objectindex",
                            NavMeshCacheResourceKind.ObjectPath => "objectpath",
                            _ => string.Empty,
                        },
                        region = (ushort)miss.Region,
                        objectIndex = miss.ObjectIndex,
                        objectPath = miss.ObjectPath ?? string.Empty,
                    },
                    JsonOptions
                );
                using var content = new ByteArrayContent(payload);
                content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
                using var response = Client.PostAsync("v1/navmesh/cache/ensure", content).GetAwaiter().GetResult();
                return response.IsSuccessStatusCode;
            }
            catch (Exception exception)
            {
                Log.Debug($"[NavMesh] Cache request failed: {exception.Message}");
                return false;
            }
        }
    }
}
