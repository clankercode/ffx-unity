// FFXU (lane B595, mp-net): which relay this run may reach, if any. Pure rules; ModRuntime gives them the run's facts.
namespace FFXU.Modding.Net
{
    /// <summary>
    /// The relay a run may connect to. The player's <c>--net-relay</c> flag wins over the saved address; without either
    /// it is <see cref="NetAddress.PublicRelay"/>. An automated run (<see cref="ModRuntime.NetRunAutomated"/>) reaches nothing but a
    /// relay on this machine that its own command line names, so no test run can ever touch a public relay, whatever the
    /// settings say.
    /// </summary>
    public static class NetGate
    {
        public const string FlagEmpty = "--net-relay has no address (write --net-relay=URL)";
        public const string AutomatedNoRelay = "an automated run connects only to a relay on this machine (--net-relay)";

        /// <summary>The flag as <see cref="Target"/> takes it: null when it is not on the command line, "" when it is there
        /// without a value (<c>--net-relay URL</c>, with a space, reads as that too).</summary>
        public static string FlagValue(string value, bool bare) => value ?? (bare ? "" : null);

        /// <summary>
        /// The run's relay, or null with why there is none. A <paramref name="flagValue"/> that names no relay is an error,
        /// not a reason to take the saved one, and a bad saved one is no reason to take the public one: the player meant
        /// another. Null: the flag was not given.
        /// </summary>
        public static NetAddress Target(string flagValue, string saved, bool automated, out string why)
        {
            bool given = flagValue != null;
            if (given && string.IsNullOrWhiteSpace(flagValue)) { why = FlagEmpty; return null; }
            if (automated && !given) { why = AutomatedNoRelay; return null; }
            string text = given ? flagValue : string.IsNullOrWhiteSpace(saved) ? NetAddress.PublicRelay : saved;
            var address = NetAddress.Parse(text, out why);
            if (address == null) return null;
            if (automated && !address.Loopback) { why = AutomatedNoRelay; return null; }
            return address;
        }
    }
}
