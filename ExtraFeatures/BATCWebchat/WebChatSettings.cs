namespace opentuner.ExtraFeatures.BATCWebchat
{
    public class WebChatSettings
    {
        // chat settings        
        public const string DefaultSigReport = "SigReport: {SN}/{SP} - ({MARGIN} / {MER}) - {SR} - {VCODEC}/{ACODEC} - {FREQ} - {TSERR}";
        public string sigreport_template = DefaultSigReport;
        public string nickname = "NONICK";
        public int chat_font_size = 10;
        public int gui_chat_width = 800;
        public int gui_chat_height = 600;
        public int gui_chat_userlist_width = 250;   // the bar between chat and user list, where the user left it (#478)
        public bool gui_autostart = false;
        public bool gui_autologin = false;
        public int gui_chat_x = 0;
        public int gui_chat_y = 0;
        public int gui_chat_windowstate = 0;

        // messages with a signal report are not shown (#451)
        public bool hide_sigreports = false;

        // the user list on the left side of the chat instead of the right side (#452)
        public bool user_list_left = false;

        // translation of the chat text with Azure Translator (issue #132, #270): on/off, the language to translate into (see
        // ChatTranslator.Languages) and the file with the API key (own key of the user, not part of these settings; empty =
        // ChatTranslator.DefaultKeyFile). The name translate_key_file of D00.10 to D01.02 is not used again: it holds a DeepL file.
        public bool translate_enabled = false;
        public string translate_language = "DE";
        public string translate_azure_key_file = "";

        // keyword alert (issue #259): a short system sound when one of the keywords (at most KeywordCount) is in the text of a new message (not in the nick of the sender)
        public const int KeywordCount = 10;
        public bool alert_enabled = false;
        public string[] alert_keywords = new string[0];
        public int alert_volume = 80;            // 0 to 100 %
        public string alert_sound_file = "";     // an own WAV file, empty = the built-in signal

        // Saved templates of before #437: {DBM} (the margin, with or without a "D" typed in front) is now {MARGIN}, and an
        // unchanged old default becomes the new one.
        public static string UpgradeSigReport(string template)
        {
            string upgraded = (template ?? "").Replace("D{DBM}", "{MARGIN}").Replace("{DBM}", "{MARGIN}");
            return upgraded == "SigReport: {SN}/{SP} - {MARGIN} - ({MER}) - {SR} - {VCODEC}/{ACODEC} - {FREQ} - {TSERR}"
                ? DefaultSigReport : upgraded;
        }
    }
}
