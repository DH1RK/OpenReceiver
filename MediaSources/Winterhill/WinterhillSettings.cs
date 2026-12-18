namespace opentuner.MediaSources.WinterHill
{ 
    public class WinterHillSettings
    {
        // websocket
        public string WinterHillWSHost = "192.168.0.122";
        public int WinterHillWSPort = 8080;
        public int WinterHillWSUdpBasePort = 9900;

        // where the WinterHill (websocket variant) sends the TS: empty = the first IPv4 address of this PC (#428)
        public string TS_Address = "";

        // number of receivers of the websocket variant: 4 for a real WinterHill, up to 12 for a virtual one (#355)
        public int WinterHillWSReceivers = 4;

        // the LNB supply of a MiniTiouner board for the WebSocket variant: 0 off, 1 13 V (vertical), 2 18 V (horizontal)
        public int LnbSupply = 0;
        public int LnbSupplyOutput = 0;             // 0 LNB-A, 1 LNB-B of the board
        public bool LnbSupplyDisplay = false;       // the state also on the Digole display of the board
        public string LnbSupplyBoard = "";          // chip serial of the board, empty: the first one

        public byte DefaultInterface = 1;

        public string WinterHillUdpHost = "192.168.0.124";
        public int WinterHillUdpBasePort = 9900;

        // second PicoTuner on Ethernet in the same instance (#301): receivers 3 and 4
        public bool SecondPicoTuner = false;
        public string WinterHillUdpHost2 = "192.168.0.125";
        public int WinterHillUdpBasePort2 = 9910;
        public uint[] LNBVoltage2 = new uint[] { 0, 0 };


        public const int MaxReceivers = 12;
        public const int MinReceivers = 1;

        public uint[] RFPort = Filled<uint>(0);


        // lnba1, lnbb1, lnba2, lnbb2
        public uint[] LNBVoltage = new uint[] { 0, 0 };

        public uint[] DefaultFrequency = Filled<uint>(10491500);
        public uint[] DefaultSR = Filled<uint>(1500);
        public uint[] DefaultOffset = Filled<uint>(9750000);
        public uint[] DefaultVolume = Filled<uint>(50);
        public int[] DefaultBalance = Filled(0);   // audio balance per receiver, -100 left .. 0 centre .. +100 right (#257)
        public bool[] DefaultMuted = Filled(true);

        private static T[] Filled<T>(T value)
        {
            T[] array = new T[MaxReceivers];
            for (int c = 0; c < array.Length; c++)
                array[c] = value;
            return array;
        }

        // Settings files from before #355 hold 4 values per array: the receivers 5 to 12 get the value of receiver 1, and the
        // number of receivers is kept in its range.
        public void Normalize()
        {
            RFPort = Extend(RFPort);
            DefaultFrequency = Extend(DefaultFrequency);
            DefaultSR = Extend(DefaultSR);
            DefaultOffset = Extend(DefaultOffset);
            DefaultVolume = Extend(DefaultVolume);
            DefaultBalance = Extend(DefaultBalance);
            DefaultMuted = Extend(DefaultMuted);

            WinterHillWSReceivers = System.Math.Max(MinReceivers, System.Math.Min(MaxReceivers, WinterHillWSReceivers));
        }

        private static T[] Extend<T>(T[] values)
        {
            T[] result = new T[MaxReceivers];
            for (int c = 0; c < result.Length; c++)
                result[c] = values != null && c < values.Length ? values[c] : (values != null && values.Length > 0 ? values[0] : default(T));
            return result;
        }
    }
}
