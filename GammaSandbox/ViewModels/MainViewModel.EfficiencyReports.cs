using System.Globalization;
using GammaSandbox.Models;

namespace GammaSandbox.ViewModels;

public partial class MainViewModel
{
    private const string EfficiencyCsvColumns = "EfficiencyType,Efficiency_Pct,EfficiencyUncertainty_Stat_Pct,ApparentEfficiency_Pct,ApparentEfficiencyUncertainty_Stat_Pct,EfficiencyStatus,EfficiencyDetails,EfficiencyUncertaintyNote,NormalizationEnergy_keV";

    private static string CsvField(string text) => "\"" + text.Replace("\"", "\"\"") + "\"";
    private static string CsvNumber(double? value, string format = "F4") => value.HasValue && double.IsFinite(value.Value)
        ? value.Value.ToString(format, CultureInfo.InvariantCulture) : string.Empty;

    private static string EfficiencyCsvFields(EfficiencyAssessment assessment, double netCounts, double countingSigma, bool manual)
    {
        double? percent = assessment.Percent(netCounts), uncertainty = assessment.UncertaintyPercent(countingSigma);
        return string.Join(",", CsvField(assessment.KindDisplay), CsvNumber(percent), CsvNumber(uncertainty),
            CsvNumber(assessment.Kind == EfficiencyKind.Apparent ? percent : null),
            CsvNumber(assessment.Kind == EfficiencyKind.Apparent ? uncertainty : null),
            CsvField(assessment.StatusDisplay(netCounts, countingSigma, manual)),
            CsvField(assessment.DetailsDisplay(netCounts, countingSigma, manual)),
            CsvField(assessment.CanCalculate ? EfficiencyAssessment.UncertaintyNote : string.Empty),
            CsvNumber(assessment.CanCalculate ? assessment.EnergyKeV : null, "F3"));
    }
}
