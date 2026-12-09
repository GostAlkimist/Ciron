using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;

// ciron-sign: firma Ed25519 del proyecto (RNF-SEG-02, regla 8).
//
//   ciron-sign keygen [--out <prefijo>]
//       Genera un par de claves Ed25519. Escribe <prefijo>.private.key y <prefijo>.public.key
//       (base64 en bruto, 32 bytes) e imprime la clave pública. La clave PRIVADA no debe
//       entrar nunca en el repositorio: guárdala como secreto (p. ej. secreto de GitHub).
//
//   ciron-sign sign <archivo> [--key <base64>] [--out <archivo.sig>]
//       Firma <archivo> con la clave privada. La clave se toma de --key, o de la variable de
//       entorno CIRON_SIGNING_KEY, o del archivo que indique CIRON_SIGNING_KEY_FILE.
//       Escribe la firma base64 (64 bytes) en <archivo>.sig salvo que se indique --out.
//
//   ciron-sign pub --key <base64>
//       Imprime la clave pública que corresponde a una clave privada (para verificar).

const int PrivateKeyLength = 32;
const int SignatureLength = 64;

try
{
    return Run(args);
}
catch (Exception e)
{
    Console.Error.WriteLine("error: " + e.Message);
    return 1;
}

int Run(string[] argv)
{
    if (argv.Length == 0)
    {
        Console.Error.WriteLine("uso: ciron-sign <keygen|sign|pub> ...");
        return 2;
    }

    switch (argv[0])
    {
        case "keygen":
            return KeyGen(Option(argv, "--out") ?? "ciron-signing");
        case "sign":
            return Sign(argv);
        case "pub":
            return PubFromPrivate(RequireKey(Option(argv, "--key")));
        default:
            Console.Error.WriteLine($"orden desconocida: {argv[0]}");
            return 2;
    }
}

int KeyGen(string prefix)
{
    var random = new SecureRandom();
    var priv = new Ed25519PrivateKeyParameters(random);
    var pub = priv.GeneratePublicKey();
    var privateBytes = priv.GetEncoded();
    var publicBytes = pub.GetEncoded();

    File.WriteAllText(prefix + ".private.key", Convert.ToBase64String(privateBytes));
    File.WriteAllText(prefix + ".public.key", Convert.ToBase64String(publicBytes));

    Console.WriteLine("Par Ed25519 generado.");
    Console.WriteLine("  privada -> " + prefix + ".private.key   (¡NO subir al repositorio! Guardar como secreto)");
    Console.WriteLine("  pública -> " + prefix + ".public.key");
    Console.WriteLine();
    Console.WriteLine("Clave pública (base64, pégala en CironTrust):");
    Console.WriteLine(Convert.ToBase64String(publicBytes));
    return 0;
}

int Sign(string[] argv)
{
    if (argv.Length < 2 || argv[1].StartsWith("--", StringComparison.Ordinal))
    {
        Console.Error.WriteLine("uso: ciron-sign sign <archivo> [--key <base64>] [--out <archivo.sig>]");
        return 2;
    }

    var path = argv[1];
    var keyText = Option(argv, "--key")
        ?? Environment.GetEnvironmentVariable("CIRON_SIGNING_KEY")
        ?? ReadKeyFile(Environment.GetEnvironmentVariable("CIRON_SIGNING_KEY_FILE"));
    var privateBytes = RequireKey(keyText);

    var data = File.ReadAllBytes(path);
    var priv = new Ed25519PrivateKeyParameters(privateBytes, 0);
    var signer = new Ed25519Signer();
    signer.Init(forSigning: true, priv);
    signer.BlockUpdate(data, 0, data.Length);
    var signature = signer.GenerateSignature();
    if (signature.Length != SignatureLength)
    {
        throw new InvalidOperationException("firma de longitud inesperada");
    }

    var outPath = Option(argv, "--out") ?? path + ".sig";
    File.WriteAllText(outPath, Convert.ToBase64String(signature));
    Console.WriteLine("Firmado: " + outPath);
    return 0;
}

int PubFromPrivate(byte[] privateBytes)
{
    var priv = new Ed25519PrivateKeyParameters(privateBytes, 0);
    Console.WriteLine(Convert.ToBase64String(priv.GeneratePublicKey().GetEncoded()));
    return 0;
}

static string? ReadKeyFile(string? file) => string.IsNullOrWhiteSpace(file) ? null : File.ReadAllText(file);

byte[] RequireKey(string? keyText)
{
    if (string.IsNullOrWhiteSpace(keyText))
    {
        throw new InvalidOperationException("falta la clave privada (--key, CIRON_SIGNING_KEY o CIRON_SIGNING_KEY_FILE)");
    }

    byte[] bytes;
    try
    {
        bytes = Convert.FromBase64String(keyText.Trim());
    }
    catch (FormatException)
    {
        throw new InvalidOperationException("la clave no es base64 válido");
    }

    return bytes.Length == PrivateKeyLength
        ? bytes
        : throw new InvalidOperationException($"la clave privada debe tener {PrivateKeyLength} bytes (tiene {bytes.Length})");
}

static string? Option(string[] argv, string name)
{
    for (var i = 0; i < argv.Length - 1; i++)
    {
        if (argv[i] == name)
        {
            return argv[i + 1];
        }
    }

    return null;
}
