using floQ.Domain.Settings;

namespace floQ.Tests.Settings;

public class CompanyProfileTests
{
    [Fact]
    public void Leeres_Profil_meldet_alle_Pflichtangaben()
        => Assert.Equal(["Name", "Straße", "PLZ", "Ort"], new CompanyProfile().GetMissingSenderFields());

    [Fact]
    public void Vollstaendiges_Profil_meldet_nichts()
        => Assert.Empty(new CompanyProfile { LegalName = "A", Street = "B", ZipCode = "1010", City = "Wien" }.GetMissingSenderFields());

    [Fact]
    public void Briefpapier_ersetzt_den_Absender_nur_im_Standard_Layout()
    {
        var profile = new CompanyProfile { LetterheadPdfPath = "letterhead/briefpapier.pdf" };
        Assert.Empty(profile.GetMissingSenderFields());
        profile.DocumentTemplate = DocumentTemplate.Minimal;
        Assert.NotEmpty(profile.GetMissingSenderFields());
    }
}
