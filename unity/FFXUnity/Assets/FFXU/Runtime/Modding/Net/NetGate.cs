// FFXU (lane B595, mp-net): which relay this run may reach, if any. Pure rules; ModRuntime gives them the run's facts.
namespace FFXU.Modding.Net
{
    /// <summary>
    /// The relay a run may connect to. The player's <c>--net-relay</c> flag wins over the saved address; without either
    /// there is none (no address is built in). An automated run (a self-test, a benchmark, a developer save: the same
    /// notion that keeps mods off) reaches nothing but a relay on this machine that its own command line names, so no
    /// test run can ever touch a public relay, whatever the settings say.
    /// </summary>
    public static class NetGate
    {
        public const string NoRelay = "no relay address is set (--net-relay)";
        public const string AutomatedNoRelay = "an automated run connects only to a relay on this machine (--net-relay)";

        /// <summary>The run's relay, or null with why there is none.</summary>
        public static NetAddress Target(string flagValue, string saved, bool automated, out string why)
        {
            bool given = !string.IsNullOrWhiteSpace(flagValue);
            if (automated && !given) { why = AutomatedNoRelay; return null; }
            string text = given ? flagValue : saved;
            if (string.IsNullOrWhiteSpace(text)) { why = NoRelay; return null; }
            var address = NetAddress.Parse(text, out why);
            if (address == null) return null;
            if (automated && !address.Loopback) { why = AutomatedNoRelay; return null; }
            return address;
        }
    }
}
