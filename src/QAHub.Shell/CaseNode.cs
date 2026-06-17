using System.Collections.ObjectModel;
using System.ComponentModel;

namespace QAHub.Shell;

/// <summary>Base con nombre editable inline (doble clic) para los nodos del navegador.</summary>
public abstract class NavNode : INotifyPropertyChanged
{
    private string _name = string.Empty;
    private bool _isEditing;
    private bool _isExpanded = true;

    public string Name
    {
        get => _name;
        set { _name = value; Raise(nameof(Name)); }
    }

    /// <summary>En edición = muestra un TextBox en vez del texto.</summary>
    public bool IsEditing
    {
        get => _isEditing;
        set { _isEditing = value; Raise(nameof(IsEditing)); }
    }

    /// <summary>Expandido/colapsado en el árbol (TwoWay con el TreeViewItem).</summary>
    public bool IsExpanded
    {
        get => _isExpanded;
        set { _isExpanded = value; Raise(nameof(IsExpanded)); }
    }

    /// <summary>Si se puede renombrar inline. Los casos (incluido "general") sí.</summary>
    public abstract bool CanRename { get; }

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Raise(string p) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(p));
}

/// <summary>Nodo "Caso (CPM)" del navegador izquierdo; contiene sus pasos.</summary>
public sealed class CaseNode : NavNode
{
    public long? CpmId { get; init; }
    public string Result { get; init; } = "Pending";
    public int Count { get; init; }
    public bool IsActive { get; init; }
    public ObservableCollection<StepNode> Steps { get; } = new();
    /// <summary>Es la sección "Sin CPM (generales)". Renombrarla la convierte en un caso real.</summary>
    public bool IsGeneral => CpmId is null;
    // Todo caso se puede renombrar; el general, al renombrarlo, se convierte en CPM.
    public override bool CanRename => true;
}

/// <summary>Nodo "Paso" dentro de un caso.</summary>
public sealed class StepNode : NavNode
{
    public long? CpmId { get; init; }
    public long? StepId { get; init; }
    public int Count { get; init; }
    /// <summary>Resultado de ejecución del paso (Pass/Fail/Blocked/Skipped/"" si sin evaluar o nodo +paso).</summary>
    public string Result { get; init; } = string.Empty;
    /// <summary>Nodo sintético "➕ Agregar paso" al final del caso (no es un paso real).</summary>
    public bool IsAddStep { get; init; }
    public override bool CanRename => StepId is not null && !IsAddStep;
}
