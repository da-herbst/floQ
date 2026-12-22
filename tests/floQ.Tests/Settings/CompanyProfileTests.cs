using floQ.Domain.Settings;

namespace floQ.Tests.Settings;

public class CompanyProfileTests
{
    [Fact]
    public void Leeres_Profil_meldet_alle_Pflichtangaben()
        => Assert.Equal(["Name", "Straße", "PLZ", "Ort"], new CompanyProfile().GetMissingSenderFields(DocumentTemplate.Classic));

    [Fact]
    public void Vollstaendiges_Profil_meldet_nichts()
        => Assert.Empty(new CompanyProfile { LegalName = "A", Street = "B", ZipCode = "1010", City = "Wien" }.GetMissingSenderFields(DocumentTemplate.Minimal));

    [Fact]
    public void Briefpapier_ersetzt_den_Absender_nur_im_klassischen_Layout()
    {
        var profile = new CompanyProfile { LetterheadPdfPath = "letterhead/briefpapier.pdf" };
        Assert.Empty(profile.GetMissingSenderFields(DocumentTemplate.Classic));
        Assert.NotEmpty(profile.GetMissingSenderFields(DocumentTemplate.Minimal));
    }
}
