namespace WinSpark.Domain.Utilities;



/// <summary>Lightweight language detection for reply validation (no external NLP deps).</summary>

public static class ReplyLanguageHelper

{

    private static readonly string[] FrenchMarkers =

    [

        "c'est", "vous", "veuillez", "n'hésitez", "nhesitez", "pour ", "une ", "des ", "les ",

        "merci", "bonjour", "bonsoir", "candidature", "processus", "suivre", "débuter", "debuter"

    ];



    private static readonly string[] EnglishMarkers =

    [

        "the ", "you ", "your ", "please", "thanks", "thank you", "hello",

        "start", "application", "help", "sure", "will ", "can "

    ];



    private static readonly string[] SpanishMarkers =

    [

        "hola", "gracias", "usted", "por favor", "cómo", "como ", "qué ", "que "

    ];



    private static readonly string[] TeluguRomanizedMarkers =

    [

        "ayindhi", "ayindi", "kada", "chestuna", "chestun", "chey", "cheste", "pampu", "veltha",

        "em ", "ela ", "nuvvu", "nee ", "naa ", "nenu", "undi", "ledu", "epudu", "epuduki",

        "baguntadhi", "avuthundi", "avutundi", "chpu", "chpu", "sare", "thini", "vela"

    ];



    private static readonly string[] HindiRomanizedMarkers =

    [

        "kya", "hai", "hain", "nahi", "acha", "theek", "bhai", "aap", "mujhe", "karo", "karoge"

    ];



    public static string DetectLanguageCode(string? text)

    {

        if (string.IsNullOrWhiteSpace(text))

            return "en";



        if (ContainsTeluguScript(text))

            return "te";



        if (ContainsDevanagariScript(text))

            return "hi";



        var lower = text.ToLowerInvariant();

        var te = ScoreMarkers(lower, TeluguRomanizedMarkers);

        var hi = ScoreMarkers(lower, HindiRomanizedMarkers);

        var fr = ScoreMarkers(lower, FrenchMarkers);

        var en = ScoreMarkers(lower, EnglishMarkers);

        var es = ScoreMarkers(lower, SpanishMarkers);

        var accented = text.Count(c => "àâäéèêëïîôùûüç".Contains(char.ToLowerInvariant(c)));



        if (te >= 1 && te >= en)

            return "te";

        if (hi >= 2 && hi >= en)

            return "hi";

        if (fr > en && fr >= es && (fr >= 2 || accented >= 2))

            return "fr";

        if (es > en && es >= 2)

            return "es";

        if (en >= fr && en >= es && en >= te)

            return "en";

        if (te >= 1)

            return "te";

        if (accented >= 2)

            return "fr";



        return "en";

    }



    public static string GetDisplayName(string languageCode) =>

        languageCode.ToLowerInvariant() switch

        {

            "fr" => "French",

            "es" => "Spanish",

            "de" => "German",

            "te" => "Telugu",

            "hi" => "Hindi",

            _ => "English"

        };



    public static bool IsLanguageMismatch(string reply, string incomingMessage)
    {
        if (string.IsNullOrWhiteSpace(reply) || string.IsNullOrWhiteSpace(incomingMessage))
            return false;

        // Short acks ("Haa", "Ok", "Hi") are too ambiguous for reliable language detection.
        if (incomingMessage.Trim().Length <= 4)
            return false;

        var replyLang = DetectLanguageCode(reply);
        var incomingLang = DetectLanguageCode(incomingMessage);
        return !string.Equals(replyLang, incomingLang, StringComparison.OrdinalIgnoreCase);
    }



    public static bool ContainsTeluguScript(string text) =>

        text.Any(c => c is >= '\u0C00' and <= '\u0C7F');



    public static bool ContainsDevanagariScript(string text) =>

        text.Any(c => c is >= '\u0900' and <= '\u097F');



    private static int ScoreMarkers(string lower, string[] markers)

    {

        var score = 0;

        foreach (var marker in markers)

        {

            if (lower.Contains(marker, StringComparison.Ordinal))

                score++;

        }



        return score;

    }

}


