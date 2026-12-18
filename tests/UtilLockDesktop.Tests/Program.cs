using UtilLock.Desktop.Core;

var failures = 0;
var total = 0;

void Check(bool condition, string name)
{
    total++;
    if (condition) return;
    failures++;
    Console.WriteLine("FALLA: " + name);
}

var config = new AppConfig { Domains = ["https://www.Ejemplo.com/ruta", "no es dominio"] };
var rules = BlockRules.From(config);

// Domains
Check(Matcher.NormalizeDomain("https://www.Ejemplo.com:443/a?b=1") == "ejemplo.com", "normaliza URL");
Check(Matcher.NormalizeDomain("porn") is null, "una palabra no es dominio");
Check(Matcher.NormalizeDomain("a.com\n1.2.3.4 banco.com") is null, "rechaza saltos de línea");
Check(Matcher.CheckAddress("ejemplo.com", rules) is not null, "dominio exacto");
Check(Matcher.CheckAddress("https://sub.ejemplo.com/x", rules) is not null, "subdominio");
Check(Matcher.CheckAddress("miejemplo.com", rules) is null, "no confunde dominio parecido");
Check(Matcher.CheckAddress("otro.org/?ir=https://ejemplo.com", rules) is null, "dominio en la consulta no cuenta");
Check(Matcher.CheckAddress("es.xvideos.com/video", rules) is not null, "lista de adultos");
Check(Matcher.CheckAddress("xvideos.com", BlockRules.From(new AppConfig { BlockAdultList = false, Keywords = [] })) is null,
    "lista de adultos desactivable");

// Keywords in URLs and searches
foreach (var word in new[] { "games", "xxx", "porn", "onlyfans", "putitas" })
    Check(Matcher.CheckAddress($"google.com/search?q={word}", rules) is not null, "búsqueda " + word);
Check(Matcher.CheckAddress("bing.com/search?q=P%C3%B3RN", rules) is not null, "acentos, mayúsculas y codificación");
Check(Matcher.CheckAddress("duckduckgo.com/?q=p%6Frn", rules) is not null, "letras codificadas");
Check(Matcher.CheckAddress("ver putitas ahora", rules) is not null, "texto de búsqueda sin URL");
Check(Matcher.CheckAddress("github.com/kelvinCB", rules) is null, "página normal");
Check(Matcher.CheckAddress("chrome://settings/games", rules) is null, "páginas internas no se tocan");
Check(Matcher.CheckAddress("", rules) is null, "barra vacía");
Check(Matcher.CheckTitle("Porn - Buscar con Google", rules) is not null, "título como respaldo");
Check(Matcher.CheckTitle("Nueva pestaña", rules) is null, "título normal");

// Hosts file
const string original = "# comentario\r\n10.0.0.28 host.docker.internal\r\n";
var blocked = HostsFile.Apply(original, rules.Domains);
Check(blocked.StartsWith(original, StringComparison.Ordinal), "hosts conserva lo anterior");
Check(blocked.Contains("0.0.0.0 www.ejemplo.com\r\n"), "hosts bloquea www");
Check(blocked.Contains(":: ejemplo.com\r\n"), "hosts bloquea IPv6");
Check(HostsFile.Apply(blocked, rules.Domains) == blocked, "hosts no se duplica");
Check(HostsFile.Remove(blocked) == original, "hosts se restaura exacto");
Check(HostsFile.Remove(original) == original, "quitar sin bloque no cambia nada");
var later = blocked + "1.2.3.4 añadido.despues\r\n";
Check(HostsFile.Remove(later) == original + "1.2.3.4 añadido.despues\r\n", "conserva líneas añadidas después");
try { HostsFile.Apply(original, ["a.com\r\n1.2.3.4 b.com"]); Check(false, "inyección en hosts"); }
catch (ArgumentException) { Check(true, "inyección en hosts"); }
try { HostsFile.Remove(HostsFile.Begin + "\r\n0.0.0.0 x.com\r\n"); Check(false, "bloque sin cierre"); }
catch (InvalidDataException) { Check(true, "bloque sin cierre"); }

// Config
var path = Path.Combine(Path.GetTempPath(), $"utillock-test-{Guid.NewGuid():N}.json");
try
{
    Check(AppConfig.Load(path).Keywords.Count == 5, "palabras iniciales");
    config.Enabled = true;
    config.Save(path);
    var loaded = AppConfig.Load(path);
    Check(loaded.Enabled && loaded.Domains.Count == 2 && loaded.Keywords.Count == 5, "guardar y leer (sin duplicar)");
}
finally { File.Delete(path); }

// Alarm
Check(AlarmRules.Rings("palabra «xxx»"), "una palabra hace sonar");
Check(AlarmRules.Rings("sitio «pornhub.com»"), "un sitio adulto conocido hace sonar");
Check(!AlarmRules.Rings("sitio «ejemplo.com»"), "un sitio añadido a mano no hace sonar");
var wav = AlarmRules.Wav();
Check(wav.Length == 44 + AlarmRules.SampleRate * 2 && wav.AsSpan(0, 4).SequenceEqual("RIFF"u8), "tono de un segundo en WAV");
var samples = Enumerable.Range(0, AlarmRules.SampleRate).Select(i => BitConverter.ToInt16(wav, 44 + i * 2)).ToArray();
Check(samples.Max() > 29000 && samples[AlarmRules.SampleRate / 4 - 100] == 0, "fuerte y con huecos entre pitidos");

MasPruebas.Run(Check);
PushUpTests.Run(Check);

Console.WriteLine($"{total - failures}/{total} pruebas correctas");
return failures == 0 ? 0 : 1;
