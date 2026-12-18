using UtilLock.Desktop.Core;
using UtilLock.Desktop.Platform;

/// <summary>Edge cases of everything that can be checked without a window or administrator rights.</summary>
internal static class MasPruebas
{
    public static void Run(Action<bool, string> check)
    {
        var rules = new BlockRules(["porn"], ["ejemplo.com"]);

        // Addresses in unusual shapes
        check(Matcher.CheckAddress("view-source:https://ejemplo.com", rules) is not null, "view-source no es una salida");
        check(Matcher.CheckAddress("https://usuario@ejemplo.com:8080/x", rules) is not null, "usuario y puerto");
        check(Matcher.CheckAddress("ejemplo.com.", rules) is not null, "punto final");
        check(Matcher.CheckAddress("EJEMPLO.COM", rules) is not null, "mayúsculas");
        check(Matcher.CheckAddress("about:blank", rules) is null, "about no se toca");
        check(Matcher.CheckAddress("   ", rules) is null, "solo espacios");
        check(Matcher.CheckAddress("porn.ejemplo.org", new BlockRules([], [])) is null, "sin reglas no bloquea");
        check(Matcher.NormalizeDomain("*.sitio.com") == "sitio.com", "comodín");
        check(Matcher.NormalizeDomain("bücher.de") == "xn--bcher-kva.de", "dominio con acentos");
        check(Matcher.NormalizeDomain("localhost") is null, "nombre sin punto");
        check(Matcher.NormalizeDomain("http://") is null, "dirección vacía");
        check(Matcher.Fold("  PÓRN ") == "porn", "normaliza palabras");

        // Rules built from the lists
        var built = BlockRules.From(new AppConfig
        {
            Keywords = ["Pórn", "porn", "a", " "],
            Domains = ["sitio.com", "https://www.sitio.com/x", "basura"],
            BlockAdultList = false,
        });
        check(built.Keywords.SequenceEqual(["porn"]), "sin duplicados ni palabras de una letra");
        check(built.Domains.SequenceEqual(["sitio.com"]), "sitios normalizados y sin inválidos");
        check(AdultDomains.All.All(d => Matcher.NormalizeDomain(d) == d), "la lista de adultos está normalizada");
        check(AdultDomains.All.Distinct().Count() == AdultDomains.All.Count, "la lista de adultos no repite");

        // Hosts
        check(HostsFile.Apply("", ["a.com"]).StartsWith(HostsFile.Begin), "hosts vacío");
        var lf = HostsFile.Apply("1.1.1.1 algo", ["a.com"]);
        check(lf.StartsWith("1.1.1.1 algo\r\n" + HostsFile.Begin), "añade salto si falta");
        check(HostsFile.Apply(lf, []) == "1.1.1.1 algo\r\n", "lista vacía quita el bloque");
        check(HostsFile.HasBlock(lf) && !HostsFile.HasBlock("nada"), "detecta el bloque");

        // What makes the system layer out of date
        static string Signature(Action<AppConfig> change)
        {
            var config = new AppConfig { Domains = ["b.com", "a.com"], Keywords = ["uno", "dos"] };
            change(config);
            return SystemBlocker.SignatureOf(config);
        }
        var initial = Signature(_ => { });
        check(Signature(c => { c.Domains.Reverse(); c.Keywords.Reverse(); }) == initial, "el orden no cambia la firma");
        check(Signature(c => c.Enabled = true) == initial, "activar no cambia la firma");
        check(Signature(c => c.Keywords.Add("tres")) != initial, "una palabra nueva cambia la firma");
        check(Signature(c => c.Domains.Add("c.com")) != initial, "un sitio nuevo cambia la firma");
        check(Signature(c => c.FamilyDns = true) != initial, "el DNS cambia la firma");
        check(Signature(c => c.BlockAdultList = false) != initial, "la lista de adultos cambia la firma");

        // Settings file
        var folder = Path.Combine(Path.GetTempPath(), $"utillock-test-{Guid.NewGuid():N}");
        var path = Path.Combine(folder, "sub", "config.json");
        try
        {
            new AppConfig { Enabled = true, FamilyDns = true, BlockAdultList = false }.Save(path);
            var saved = AppConfig.Load(path);
            check(saved.Enabled && saved.FamilyDns && !saved.BlockAdultList, "guarda los interruptores y crea la carpeta");
            check(!File.Exists(path + ".tmp"), "no deja temporales");
            File.WriteAllText(path, "{ esto no es json");
            check(!AppConfig.Load(path).Enabled, "un archivo roto no rompe la app");
            check(File.ReadAllText(path + ".roto") == "{ esto no es json", "guarda copia del archivo roto");
            File.WriteAllText(path, "null");
            check(AppConfig.Load(path).Keywords.Count == 5, "archivo vacío de datos");
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }

        // Alarm
        check(AdultDomains.All.All(d => AlarmRules.Rings($"sitio «{d}»")), "toda la lista de adultos hace sonar");
        check(!AlarmRules.Rings("sitio «pornhub.com.otro»") && !AlarmRules.Rings("Prueba de la alarma"), "otros motivos no");
    }
}
