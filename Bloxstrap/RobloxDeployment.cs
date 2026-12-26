namespace Bloxstrap
{
    public static class RobloxDeployment
    {
        #region Properties
        public const string DefaultChannel = "LIVE";

        private static Dictionary<string, ClientVersion> ClientVersionCache = new();

        // a list of roblox deployment locations that we check for, in case one of them don't work
        private static List<string> BaseUrls = new()
        {
            "http://setup.hexagon.pw" // hexagon only has one setup, they don't use aws and i don't have the cloudflare link
            //"https://setup.rbxcdn.com",
            //"https://setup-ak.rbxcdn.com",
            //"https://roblox-setup.cachefly.net",
            //"https://s3.amazonaws.com/setup.hexagon.pw"
        };

        private static string? _baseUrl = null;

        public static string BaseUrl
        {
            get
            {
                const string LOG_IDENT = "DeployManager::DefaultBaseUrl.Set";

                if (string.IsNullOrEmpty(_baseUrl))
                {
                    // check for a working accessible deployment domain
                    foreach (string attemptedUrl in BaseUrls)
                    {
                        App.Logger.WriteLine(LOG_IDENT, $"Testing connection to '{attemptedUrl}'...");

                        try
                        {
                            var response = App.HttpClient.GetAsync($"{attemptedUrl}/version").Result;

                            if (!response.IsSuccessStatusCode)
                                throw new HttpResponseException(response);

                            App.Logger.WriteLine(LOG_IDENT, "Connection successful!");
                            _baseUrl = attemptedUrl;
                            break;
                        }
                        catch (Exception ex)
                        {
                            App.Logger.WriteLine(LOG_IDENT, "Connection failed!");
                            App.Logger.WriteException(LOG_IDENT, ex);
                            continue;
                        }
                    }

                    if (string.IsNullOrEmpty(_baseUrl))
                        throw new Exception("Could not find an accessible Roblox deployment mirror, likely due to a bad internet connection. Please launch again.");
                }

                return _baseUrl;
            }
        }
        #endregion

        public static string GetLocation(string resource, string? channel = null)
        {
            if (string.IsNullOrEmpty(channel))
                channel = App.Settings.Prop.Channel;

            string location = BaseUrl;

            if (channel.ToLowerInvariant() != DefaultChannel.ToLowerInvariant())
                location += $"/channel/{channel.ToLowerInvariant()}";

            location += resource;

            return location;
        }

        public static async Task<ClientVersion> GetInfo(string channel, bool extraInformation = false)
        {
            const string LOG_IDENT = "RobloxDeployment::GetInfo";

            App.Logger.WriteLine(LOG_IDENT, $"Getting deploy info for channel {channel} (extraInformation={extraInformation})");

            ClientVersion clientVersion;

            if (ClientVersionCache.ContainsKey(channel))
            {
                App.Logger.WriteLine(LOG_IDENT, "Deploy information is cached");
                clientVersion = ClientVersionCache[channel];
            }
            else
            {
                /* hexagon bootstrapper current version dates thingy works like this:
                 * version - 2015
                 * version2012 - 2012
                 * version2013 - 2013
                 * version2014 - 2014
                 * 
                 * strange thing is that they're hosted in a cloudflare bucket so it DOWNLOADS instead like showing like aws
                 * currently we have no multi-client support so we're using 2015 as it is the most popular. sorry not sorry!
                 */
                string path = $"/version";//$"/v2/client-version/WindowsPlayer/channel/{channel}";
                HttpResponseMessage deployInfoResponse;

                try
                {
                    deployInfoResponse = await App.HttpClient.GetAsync("https://setup.hexagon.pw" + path);
                }
                catch (Exception ex)
                {
                    App.Logger.WriteLine(LOG_IDENT, "Failed to contact setup! Cannot install client!!");
                    App.Logger.WriteException(LOG_IDENT, ex);
                    deployInfoResponse = await App.HttpClient.GetAsync("https://clientsettings.hexagon.pw" + path); // this will not work, cheeky hack
                }

                string rawResponse = await deployInfoResponse.Content.ReadAsStringAsync();

                if (!deployInfoResponse.IsSuccessStatusCode)
                {
                    // 400 = Invalid binaryType.
                    // 404 = Could not find version details for binaryType.
                    // 500 = Error while fetching version information.
                    // either way, we throw

                    App.Logger.WriteLine(LOG_IDENT,
                        "Failed to fetch deploy info!\r\n" +
                        $"\tStatus code: {deployInfoResponse.StatusCode}\r\n" +
                        $"\tResponse: {rawResponse}"
                    );

                    throw new HttpResponseException(deployInfoResponse);
                }

                //clientVersion = JsonSerializer.Deserialize<ClientVersion>(rawResponse)!;
                clientVersion = new ClientVersion
                { // these are dummy responses, other than Version. shouldn't impact anything right???
                    Version = "0.000.0.0000000",
                    IsBehindDefaultChannel = true,
                    Timestamp = DateTime.UtcNow,
                    BootstrapperVersion = "no",
                    VersionGuid = rawResponse
                };
            }

            // check if channel is behind LIVE
            if (channel != DefaultChannel)
            {
                var defaultClientVersion = await GetInfo(DefaultChannel);

                if (Utilities.CompareVersions(clientVersion.Version, defaultClientVersion.Version) == -1)
                    clientVersion.IsBehindDefaultChannel = true;
            }

            // for preferences
            if (extraInformation && clientVersion.Timestamp is null)
            {
                App.Logger.WriteLine(LOG_IDENT, "Getting extra information...");

                string manifestUrl = GetLocation($"/{clientVersion.VersionGuid}-rbxPkgManifest.txt", channel);

                // get an approximate deploy time from rbxpkgmanifest's last modified date
                //HttpResponseMessage pkgResponse = await App.HttpClient.GetAsync(manifestUrl);

                //if (pkgResponse.Content.Headers.TryGetValues("last-modified", out var values))
                //{
                //    string lastModified = values.First();
                //    App.Logger.WriteLine(LOG_IDENT, $"{manifestUrl} - Last-Modified: {lastModified}");
                //    clientVersion.Timestamp = DateTime.Parse(lastModified).ToLocalTime();
                //}
                App.Logger.WriteLine(LOG_IDENT, $"{manifestUrl} - Last-Modified: no idea man");
            }

            ClientVersionCache[channel] = clientVersion;

            return clientVersion;
        }
    }
}
