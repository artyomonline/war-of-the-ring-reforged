/// <summary>Where the smokes and proofs put their pictures: the system's temporary folder.</summary>
public static class ProofFolder { public static string Path => System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetTempPath()); }
