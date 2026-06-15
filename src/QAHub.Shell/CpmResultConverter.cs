using System.Collections;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Data;

namespace QAHub.Shell;

/// <summary>
/// Devuelve el resultado de prueba (Pass/Fail/Blocked/Skipped/Pending) de una
/// tarjeta (CPM) tomándolo de la primera evidencia del grupo. Se enlaza a los
/// Items del grupo en el encabezado de la tarjeta.
/// </summary>
public sealed class CpmResultConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        foreach (var row in Flatten(value as IEnumerable))
            return row.CpmResult; // todas las filas del grupo comparten el mismo CPM
        return string.Empty;
    }

    private static IEnumerable<SessionWindow.EvidenceRow> Flatten(IEnumerable? items)
    {
        if (items is null) yield break;
        foreach (var item in items)
        {
            if (item is CollectionViewGroup group)
                foreach (var inner in Flatten(group.Items)) yield return inner;
            else if (item is SessionWindow.EvidenceRow row)
                yield return row;
        }
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
