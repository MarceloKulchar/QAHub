using System.Collections;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Data;

namespace QAHub.Shell;

/// <summary>
/// Estado consolidado de una tarjeta (CPM): recorre sus evidencias reales y
/// devuelve "Error" si alguna falla (archivo o registro), "OK" si todas están
/// validadas, "Pendiente" si quedan sin verificar, o "" si no hay evidencias.
/// Se enlaza a los Items del grupo en el encabezado de la tarjeta.
/// </summary>
public sealed class CpmStatusConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool any = false, anyError = false, anyPending = false;

        foreach (var row in Flatten(value as IEnumerable))
        {
            if (row.IsPlaceholder || row.IsDeleted) continue;
            any = true;

            bool fileError = row.IntegrityLabel is "Alterada" or "Sin archivo" or "Error";
            bool recordError = row.RecordLabel is "Alterado" or "Cadena rota";
            if (fileError || recordError) { anyError = true; continue; }

            // "Pendiente" = todavía sin verificar el archivo.
            if (row.IntegrityLabel != "OK") anyPending = true;
        }

        if (!any) return string.Empty;
        if (anyError) return "Error";
        return anyPending ? "Pendiente" : "OK";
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
