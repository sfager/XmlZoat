namespace XmlZoat.Compatibility;

/// <summary>How closely <see cref="XslCompiledTransform"/> follows <c>System.Xml.Xsl.XslCompiledTransform</c> where it departs from the XSLT 1.0 specification (design.md Section 10).</summary>
public enum CompatibilityProfile
{
    /// <summary>Follow the specification. Errors that XSLT 1.0 lets a processor recover from are recovered from, as the specification describes.</summary>
    Spec = 0,

    /// <summary>Reproduce the behaviour of <c>XslCompiledTransform</c>. Each difference this removes is listed in <c>docs/compatibility.md</c>.</summary>
    MatchBcl = 1,
}
