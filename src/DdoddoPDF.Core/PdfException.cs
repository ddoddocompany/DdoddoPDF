namespace DdoddoPDF.Core;

public class PdfException(string message) : Exception(message);

/// <summary>암호가 걸린 문서이거나 암호가 틀렸다.</summary>
public sealed class PdfPasswordException(string message) : PdfException(message);
