// Plain-language explanations shown by the (i) icons in the PHY details view.

using System;
using System.Collections.Generic;

namespace WifiBssidConnector
{
    internal static class PhyHelp
    {
        private static readonly Dictionary<string, string> Rows = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // hero tiles
            { "Standard", "The newest Wi-Fi generation this access point advertises: Wi-Fi 4 (n), 5 (ac), 6 (ax), 6E (ax in 6 GHz) or 7 (be)." },
            { "Max PHY rate (AP)", "Theoretical top raw speed over the air using every stream, the widest channel, the highest MCS and the shortest guard interval the AP advertises. Real throughput is usually 50-70% of the link rate." },
            { "Max for a 2x2 client", "Top raw speed a typical laptop or phone with two antennas could reach on this AP. Most devices are 2x2, so this is the realistic ceiling." },
            { "Channel width", "How much spectrum the AP uses. Doubling the width roughly doubles speed but picks up more interference and reaches less far." },
            { "Top modulation", "The densest QAM the AP supports. More bits per symbol means more speed but needs a very clean, strong signal: 256-QAM about -60 dBm, 1024-QAM about -55 dBm, 4096-QAM closer still." },
            { "Signal", "Received signal strength (RSSI) of this AP's beacons at your adapter. -50 dBm is excellent, -67 dBm is good for video calls, below -75 dBm is weak." },

            // live link
            { "PHY in use", "The radio type Windows reports for the current connection." },
            { "Rx rate", "Current download link rate reported by the driver. It changes all the time as the radio adapts to signal and interference." },
            { "Tx rate", "Current upload link rate reported by the driver." },
            { "Signal quality", "Windows' 0-100% link quality, roughly linear between -100 dBm (0%) and -50 dBm (100%)." },
            { "Rx setting (estimated)", "MCS, number of streams and guard interval that produce exactly the reported Rx rate. Windows doesn't expose these directly, so it's worked out; when two settings give the same rate both are shown." },
            { "Tx setting (estimated)", "MCS, number of streams and guard interval that produce exactly the reported Tx rate (worked out, not reported)." },

            // channel & bss
            { "SSID", "The network name. Several access points (BSSIDs) can share one SSID." },
            { "BSSID", "The MAC address of this particular radio on the access point. It's what this app locks the connection to." },
            { "Band", "2.4 GHz reaches further and goes through walls better, 5 GHz is faster, 6 GHz (Wi-Fi 6E/7) is fastest and cleanest but shortest range." },
            { "Primary channel", "The 20 MHz channel where beacons and control frames are sent. Wider channels extend from it." },
            { "Operating width", "Total channel width currently used for data." },
            { "Centre frequency", "Middle of the whole wide channel. 80 and 160 MHz channels are named by their centre channel." },
            { "Covers", "Frequency range occupied by the full channel width." },
            { "Secondary 20 MHz", "For a 40 MHz channel, which side of the primary channel the second 20 MHz sits." },
            { "DFS (radar) channel", "5 GHz channels 52-144 are shared with radar. The AP must listen for 1+ minute before using them and must move away if radar appears, which briefly drops clients." },
            { "Beacon interval", "How often the AP announces itself, in time units (1 TU = 1.024 ms). 100 TU (~102 ms) is standard." },
            { "AP uptime (TSF)", "The AP's internal timer, which usually starts at boot, so it shows roughly how long the radio has been up." },
            { "Capability flags", "The 16-bit capability field from the beacon, decoded below." },
            { "ESS", "Set for a normal access point (infrastructure network), not ad-hoc." },
            { "Privacy", "Encryption is required to join." },
            { "Privacy bit", "Encryption is required to join." },
            { "Short preamble", "Allows the shorter 802.11b preamble, which saves airtime at 2.4 GHz." },
            { "Short slot time", "Uses the 9 µs slot instead of 20 µs. Off means old 802.11b devices are nearby, which slows everyone down." },
            { "Short slot", "Uses the 9 µs slot instead of 20 µs. Off means old 802.11b devices are nearby." },
            { "Spectrum management (802.11h)", "Supports DFS and transmit power control, required for most 5 GHz channels." },
            { "Spectrum mgmt", "Supports DFS and transmit power control (802.11h)." },
            { "QoS", "Supports quality of service (traffic priorities)." },
            { "APSD", "Automatic power save delivery, which helps phones save battery." },
            { "Radio measurement", "Supports 802.11k radio measurements (helps clients roam)." },
            { "DTIM period", "Every Nth beacon carries buffered broadcast traffic. Higher saves client battery but delays broadcasts." },
            { "Associated clients", "Number of devices connected to this AP, from the BSS Load element. Not every AP reports it." },
            { "Channel utilisation", "How busy the channel is as seen by the AP: 0% idle, 100% fully used. Above ~50% you'll feel it." },
            { "Admission capacity", "Remaining airtime the AP can promise to admission-controlled (voice/video) traffic." },
            { "BSSID type", "Whether this BSSID is the main (transmitted) one or a virtual BSSID sharing the same radio." },
            { "WLAN PHY type", "Radio type Windows assigned to this BSS entry." },

            // legacy
            { "Supported rates", "Old 802.11a/b/g rates the AP accepts (1-54 Mbps)." },
            { "Basic (mandatory) rates", "Rates every client must support. APs that drop 1-11 Mbps here keep slow 802.11b devices out and free up airtime." },
            { "Membership selectors", "Special values in the rate list saying the AP requires HT, VHT, HE or SAE-H2E support to join." },
            { "HT PHY required", "Only Wi-Fi 4 or newer devices may join." },
            { "VHT PHY required", "Only Wi-Fi 5 or newer devices may join." },
            { "HE PHY required", "Only Wi-Fi 6 or newer devices may join." },
            { "SAE hash-to-element only", "WPA3 must use the newer hash-to-element password method (required in 6 GHz)." },
            { "ERP: non-ERP (11b) present", "802.11b devices are nearby or connected." },
            { "ERP: protection in use", "The AP sends protection frames for old 802.11b devices, which costs airtime." },
            { "ERP: long preamble required", "A device needs the long preamble, slightly slowing 2.4 GHz." },

            // HT
            { "Channel widths", "Channel widths the AP is able to use." },
            { "40 MHz in 2.4 GHz", "Whether 40 MHz is used at 2.4 GHz. Usually best off there, since only three channels don't overlap." },
            { "40 MHz intolerant", "Asks nearby APs not to use 40 MHz at 2.4 GHz." },
            { "Short GI 20 MHz", "Short guard interval (0.4 µs instead of 0.8 µs) on 20 MHz channels, about 11% faster." },
            { "Short GI 40 MHz", "Short guard interval on 40 MHz channels, about 11% faster." },
            { "Short GI 80 MHz", "Short guard interval on 80 MHz channels, about 11% faster." },
            { "Short GI 160 / 80+80", "Short guard interval on 160 MHz channels." },
            { "LDPC coding", "A stronger error-correction code than the old BCC. It gives better range at the same speed." },
            { "Rx LDPC", "Can receive LDPC-coded frames (better error correction)." },
            { "LDPC in payload", "Supports LDPC error correction." },
            { "HT-Greenfield", "A Wi-Fi 4 mode without legacy preamble. Rarely used." },
            { "Tx STBC", "Space-time block coding: sends the same data from two antennas to make single-antenna clients more reliable at range." },
            { "Rx STBC", "Can receive STBC-coded frames." },
            { "STBC Tx / Rx <=80", "Space-time block coding transmit/receive for channels up to 80 MHz." },
            { "SM power save", "Spatial multiplexing power save: lets a client switch off extra antennas to save battery." },
            { "DSSS/CCK in 40 MHz", "Allows old 802.11b rates in 40 MHz mode." },
            { "Max A-MSDU", "Largest aggregated packet the AP accepts. Bigger means less overhead." },
            { "Max A-MPDU", "Largest burst of frames sent with a single acknowledgement. Bigger means higher throughput." },
            { "Min MPDU spacing", "Minimum gap between frames inside an aggregate." },
            { "Max MPDU length", "Largest single frame the AP accepts." },
            { "Rx MCS per stream", "Modulation and coding levels supported for each number of streams." },
            { "Tx MCS per stream", "Transmit modulation levels supported for each number of streams." },
            { "MCS 32 (40 MHz dup.)", "Special robust 6 Mbps mode that duplicates data on both 20 MHz halves." },
            { "Highest Rx data rate", "Highest rate the AP says it can receive." },
            { "Spatial streams (Rx)", "Number of independent data streams (antennas) the AP can receive. More streams multiply speed." },
            { "Spatial streams (Rx / Tx)", "Number of independent data streams the AP can receive and send. Speed scales with the number of streams the client also has." },
            { "Max spatial streams", "Most data streams the AP supports. A client only uses as many as it has antennas." },
            { "TxBF capabilities", "Beamforming: the AP steers its signal toward each client for better range and speed." },
            { "Op: primary channel", "Primary 20 MHz channel in use." },
            { "Op: secondary channel", "Where the second 20 MHz sits for 40 MHz operation." },
            { "Op: STA channel width", "Whether clients may use wider than 20 MHz." },
            { "Op: RIFS", "Reduced inter-frame spacing (rarely used)." },
            { "Op: HT protection", "Protection mode for older devices. Anything other than 'none' costs some airtime." },
            { "Op: non-greenfield STAs", "Devices that can't use greenfield mode are connected." },
            { "Op: OBSS non-HT", "Old non-Wi-Fi 4 devices detected on nearby networks." },
            { "Op: basic MCS set", "MCS levels every client must support." },

            // VHT
            { "160 MHz", "Supports a single 160 MHz channel (twice 80 MHz)." },
            { "80+80 MHz", "Supports two separate 80 MHz pieces working as one 160 MHz channel." },
            { "40/80 MHz in 5/6 GHz", "Supports 40 and 80 MHz channels in 5/6 GHz." },
            { "SU beamformer", "Can beamform toward a single client to improve its signal." },
            { "SU beamformee", "Can be the target of beamforming from another device." },
            { "MU beamformer (MU-MIMO)", "Multi-user MIMO: can send to several clients at the same moment using separate beams." },
            { "MU beamformer (DL MU-MIMO)", "Downlink multi-user MIMO: sends to several clients at once." },
            { "MU beamformee", "Can receive multi-user MIMO transmissions." },
            { "Beamformee STS", "How many space-time streams it can use when being beamformed." },
            { "Sounding dimensions", "Number of antennas used for beamforming sounding. Usually the AP's antenna count minus one." },
            { "Beamformee STS <=80 / >80", "Beamformee space-time streams for channels up to 80 MHz and wider." },
            { "Sounding dims <=80 / >80", "Beamforming sounding dimensions (antennas minus one) for channels up to 80 MHz and wider." },
            { "TXOP power save", "Lets clients sleep during other devices' transmissions." },
            { "+HTC-VHT", "Supports the VHT link-adaptation control field." },
            { "+HTC-HE", "Supports the HE control field (link adaptation, OM control, etc.)." },
            { "Link adaptation", "Can feed back the best MCS to use, which speeds up rate selection." },
            { "Extended NSS BW support", "Clients may use fewer streams at 160 MHz than at 80 MHz (common on Wi-Fi 5/6 160 MHz devices)." },
            { "MCS <= 80 MHz (Rx)", "Highest MCS per number of streams the AP can receive on channels up to 80 MHz." },
            { "MCS <= 80 MHz (Tx)", "Highest MCS per number of streams the AP can transmit on channels up to 80 MHz." },
            { "MCS 160 MHz (Rx / Tx)", "Highest MCS per number of streams on 160 MHz channels." },
            { "MCS 80+80 MHz (Rx / Tx)", "Highest MCS per number of streams on 80+80 MHz channels." },
            { "Highest long-GI rate Rx / Tx", "Highest data rate the AP declares with the normal guard interval." },
            { "Op: channel width", "Channel width currently in operation." },
            { "Op: centre segment 0 / 1", "Centre channel(s) of the wide channel. Segment 1 is set for 160 or 80+80 MHz." },
            { "Op: basic HE-MCS", "HE MCS levels every client must support." },

            // HE / EHT
            { "OFDMA (UL MU) - always in HE", "OFDMA splits a channel into small resource units so many devices can send at once. It's mandatory in Wi-Fi 6 and cuts latency when many devices are busy." },
            { "1024-QAM (MCS 10-11)", "Wi-Fi 6 modulation carrying 10 bits per symbol, 25% faster than 256-QAM. It needs a very strong signal." },
            { "4096-QAM (MCS 12-13)", "Wi-Fi 7 modulation carrying 12 bits per symbol, 20% faster than 1024-QAM. It needs an excellent signal, usually in the same room." },
            { "TWT responder (target wake time)", "Target Wake Time: the AP schedules when each client wakes up, which saves a lot of battery on phones and IoT devices." },
            { "TWT requester", "Can ask for target wake time schedules." },
            { "Broadcast TWT", "Group wake schedules shared by many clients." },
            { "Protected TWT", "TWT setup frames are protected by encryption." },
            { "OM control", "Operating mode control: a client can change its width or streams on the fly to save power." },
            { "Full-BW UL MU-MIMO", "Several clients can send to the AP at once over the full channel with separate beams." },
            { "Partial-BW UL MU-MIMO", "Uplink multi-user MIMO inside part of the channel (combined with OFDMA)." },
            { "Partial-BW DL MU-MIMO", "Downlink multi-user MIMO inside part of the channel." },
            { "Doppler Tx / Rx", "Extra training symbols for moving devices (mostly outdoors)." },
            { "PPE thresholds present", "Packet extension padding details, which give the receiver time to decode dense frames." },
            { "Op: BSS colour", "A 1-63 tag that lets devices ignore frames from neighbouring networks on the same channel, so more can transmit at once (spatial reuse)." },
            { "Op: default PE duration", "Default packet extension time at the end of frames." },
            { "Op: TWT required", "Clients must use target wake time." },
            { "Op: TXOP RTS threshold", "Transmissions longer than this use RTS/CTS protection." },
            { "Op: co-hosted BSS (multiple BSSID)", "Several networks (SSIDs) share this radio, advertised in one beacon." },
            { "Op: ER SU disabled", "Extended-range single-user mode is turned off." },
            { "6 GHz: primary channel", "Primary 20 MHz channel in the 6 GHz band." },
            { "6 GHz: channel width", "Channel width in the 6 GHz band." },
            { "6 GHz: centre ch 0 / 1", "Centre channel(s) of the wide 6 GHz channel." },
            { "6 GHz: duplicate beacon", "Beacons are repeated on every 20 MHz piece so clients find the AP faster." },
            { "6 GHz: min rate", "Lowest data rate used in 6 GHz." },
            { "6 GHz: AP power type", "Low Power Indoor (LPI), Standard Power (AFC-controlled) or Very Low Power. It sets how loud the AP may transmit." },
            { "320 MHz in 6 GHz", "Wi-Fi 7 super-wide channel, double the speed of 160 MHz. 6 GHz only." },
            { "Beamformee SS <=80 / 160 / 320", "Beamformee spatial streams per channel width." },
            { "EHT MAC capabilities", "Wi-Fi 7 MAC features (EPCS priority, OM control, etc.)." },
            { "Op: basic EHT-MCS/NSS", "EHT MCS levels every client must support." },
            { "Op: centre ch 0 / 1", "Centre channel(s) of the Wi-Fi 7 channel." },
            { "Op: punctured subchannels", "Preamble puncturing: busy 20 MHz pieces are skipped so the rest of a wide channel can still be used instead of falling back to a narrower one." },
            { "Op: punctured 20 MHz subchannels", "Preamble puncturing: busy 20 MHz pieces are skipped so the rest of a wide channel can still be used." },
            { "Op: channel switch", "The AP is about to move to another channel." },

            // MLO
            { "MLD MAC address", "Address of the whole multi-link device. One Wi-Fi 7 AP with several bands appears as one device on this address." },
            { "This link ID", "Which link (radio) of the multi-link AP this BSSID is." },
            { "AP MLD ID", "Identifies which AP MLD this BSS belongs to when several share a radio." },
            { "Max simultaneous links", "How many bands a Wi-Fi 7 client can use at the same time with this AP." },
            { "EMLSR (enhanced single radio)", "The client listens on several bands but transmits on whichever is free first, which cuts latency." },
            { "EMLMR (enhanced multi radio)", "The client uses several radios on several bands at once." },
            { "Other links", "Other bands of the same multi-link AP." },
            { "TID-to-link mapping", "Lets the AP steer specific traffic types onto specific bands." },
            { "Parameter set count", "Changes whenever the AP's settings change, so clients know to re-read them." },
            { "Profiles in beacon", "Number of other links described in full inside this beacon." },

            // power
            { "Country", "Regulatory domain. It decides which channels and power levels are allowed." },
            { "Power constraint", "How much the AP asks clients to lower their power below the regulatory maximum." },
            { "AP transmit power (TPC)", "The AP's actual transmit power, reported for 802.11h transmit power control." },
            { "DFS / radar detection", "Dynamic frequency selection for radar channels." },
            { "Channel switch announced", "The AP announced it will move to another channel (for example after detecting radar)." },

            // security
            { "RSN (WPA2/WPA3)", "Robust Security Network element: the modern WPA2/WPA3 security description." },
            { "RSN version", "Always 1." },
            { "Group cipher", "Encryption for broadcast/multicast traffic. CCMP (AES) is normal; TKIP is legacy and slow." },
            { "Pairwise ciphers", "Encryption for your own traffic. CCMP-128 (AES) is standard, GCMP-256 is used by WPA3-192/Wi-Fi 7." },
            { "Key management (AKM)", "How you authenticate. PSK = WPA2 password, SAE = WPA3 password, 802.1X = enterprise login, FT = fast roaming variant, OWE = encrypted open network." },
            { "PMF (802.11w)", "Protected management frames stop forged disconnect attacks. Required for WPA3 and Wi-Fi 6E/7." },
            { "Group management cipher", "Cipher protecting broadcast management frames when PMF is on." },
            { "Pre-authentication", "Clients may authenticate with neighbour APs in advance (802.1X networks)." },
            { "PTKSA / GTKSA replay counters", "Replay counters per key. More allows QoS traffic without false replay drops." },
            { "Extended key ID", "Allows rekeying without a brief traffic interruption." },
            { "SPP A-MSDU capable", "Protects aggregated frames against a known injection attack." },
            { "OCV (operating channel validation)", "Protects against attacks that trick devices onto a different channel." },
            { "SAE hash-to-element (H2E)", "Newer, side-channel resistant WPA3 password method. Required in 6 GHz." },
            { "WPA (v1) element", "Old WPA1 security element. Present only for compatibility with very old devices." },

            // QoS
            { "U-APSD (power save)", "Unscheduled automatic power save delivery: phones sleep between voice packets." },

            // roaming
            { "802.11k radio measurement", "The AP can give clients a list of neighbour APs so they roam faster and more smartly." },
            { "802.11r fast transition", "Fast roaming: keys are pre-shared between APs so switching takes milliseconds, which helps calls stay up." },
            { "FT over DS", "Fast transition handshake can go through the current AP over the wired network." },
            { "Neighbour report", "Can tell clients about nearby APs (802.11k)." },
            { "Link measurement", "Can measure link quality with clients (802.11k)." },
            { "Beacon report (passive/active/table)", "Can ask clients which APs they hear (802.11k)." },
            { "Extended capabilities", "Extra features flagged by the AP: BSS transition (802.11v), TWT, multiple BSSID, etc." },
            { "MBO / OCE (agile multiband)", "Wi-Fi Agile Multiband: the AP steers clients to better bands or APs." },

            // device
            { "WPS", "Wi-Fi Protected Setup. It's insecure (PIN brute force) and best left off, but its element often reveals the router make and model." },
            { "WPS state", "Whether WPS is configured on the AP." },
            { "Chipset hint", "Wi-Fi chip vendor guessed from vendor-specific elements (Broadcom, Qualcomm, MediaTek, etc.)." },
            { "Vendor elements", "Vendor-specific elements in the beacon, identified by their OUI (company ID)." },

            // raw
            { "Element type", "802.11 information element number and name." },
            { "Note", "" },
        };

        private static readonly KeyValuePair<string, string>[] Sections =
        {
            new KeyValuePair<string, string>("Live link", "What your adapter is doing right now on this AP. Only shown when you're connected to it."),
            new KeyValuePair<string, string>("Channel & BSS", "Where the AP sits in the spectrum and its basic beacon settings."),
            new KeyValuePair<string, string>("Legacy rates", "Original 802.11a/b/g rates (1-54 Mbps). Every AP still lists these for compatibility."),
            new KeyValuePair<string, string>("Wi-Fi 4", "802.11n (HT, 2009): up to 4 streams, 40 MHz, 64-QAM, 600 Mbps max."),
            new KeyValuePair<string, string>("Wi-Fi 5", "802.11ac (VHT, 2013): 5 GHz only, 80/160 MHz, 256-QAM, downlink MU-MIMO."),
            new KeyValuePair<string, string>("Wi-Fi 6", "802.11ax (HE, 2019): OFDMA, 1024-QAM, BSS colouring and target wake time. Wi-Fi 6E adds the 6 GHz band."),
            new KeyValuePair<string, string>("Wi-Fi 7 multi", "Multi-Link Operation: one Wi-Fi 7 AP talks to a client over several bands at once for more speed and lower latency."),
            new KeyValuePair<string, string>("Wi-Fi 7", "802.11be (EHT, 2024): 320 MHz channels, 4096-QAM, multi-link operation and preamble puncturing."),
            new KeyValuePair<string, string>("Neighbour", "Reduced Neighbour Report: other APs and bands (often the same router's 6 GHz radio) advertised in this beacon."),
            new KeyValuePair<string, string>("Power & regulatory", "Country rules, allowed transmit power and radar (DFS) behaviour."),
            new KeyValuePair<string, string>("Security", "Encryption and login method the AP requires."),
            new KeyValuePair<string, string>("QoS", "Wi-Fi Multimedia priorities: voice, video, best effort and background traffic get different access timing."),
            new KeyValuePair<string, string>("Roaming", "Features that help devices move between access points smoothly (802.11k/v/r)."),
            new KeyValuePair<string, string>("Device info", "What the AP says about itself: manufacturer, model and chipset clues."),
            new KeyValuePair<string, string>("Raw", "Every information element in the beacon, with its ID, length and bytes, for deep inspection."),
        };

        public static string Row(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            string n = name.Trim();
            string s;
            if (Rows.TryGetValue(n, out s)) return s.Length > 0 ? s : null;
            if (n.StartsWith("MCS/NSS")) return "Highest EHT MCS (modulation) for each number of streams at this channel width.";
            if (n.EndsWith("stream") || n.EndsWith("streams")) return "HT MCS range available with this many spatial streams (MCS 0-7 per stream).";
            if (n.StartsWith("ch ")) return "Maximum transmit power allowed on these channels in this country.";
            if (n.StartsWith("link ")) return "Another band/radio of the same multi-link AP.";
            if (n.StartsWith("Op: ")) return "Operating parameter the AP is currently using (as opposed to what it's capable of).";
            return null;
        }

        public static string Section(string title)
        {
            if (string.IsNullOrEmpty(title)) return null;
            foreach (var kv in Sections)
                if (title.StartsWith(kv.Key)) return kv.Value;
            return null;
        }
    }
}
