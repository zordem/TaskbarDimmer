// Finds out which version is the newest one released on GitHub.
//
// The address below always redirects to the page of the newest release, for example to
// ".../releases/tag/v1.2.0". Only that redirect is read. The page itself is not loaded, nothing
// is downloaded and nothing is sent apart from the request itself.

using System;
using System.Net;

namespace TaskbarDimmer
{
    static class Releases
    {
        public const string Page = "https://github.com/zordem/TaskbarDimmer/releases/latest";

        // Returns the newest released version, or null if there was no answer (no network, for
        // example). This waits for the network, so it must not run on the main thread.
        public static Version Latest()
        {
            try
            {
                // GitHub requires TLS 1.2. By itself this old runtime offers only the outdated
                // versions before it, so allow 1.2 and nothing older.
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;

                HttpWebRequest request = (HttpWebRequest)WebRequest.Create(Page);
                request.Method = "HEAD";            // the headers are enough
                request.AllowAutoRedirect = false;  // the redirect is the answer
                request.Timeout = 15000;
                request.UserAgent = "TaskbarDimmer";

                using (WebResponse response = request.GetResponse())
                {
                    string target = response.Headers["Location"] ?? "";
                    int tag = target.LastIndexOf("/tag/v");
                    if (tag < 0) return null;

                    Version version;
                    return Version.TryParse(target.Substring(tag + 6), out version) ? version : null;
                }
            }
            catch (Exception) { return null; }
        }
    }
}
