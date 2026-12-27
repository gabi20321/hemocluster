namespace HemoCluster.Domain.Cells;

public static class CellClasses
{
    // the worker's model classes plus BLAST, which the model cannot predict but a reviewer must be able to assign
    public static readonly IReadOnlySet<string> Reviewable = new HashSet<string>
    {
        "NEUTROPHIL", "EOSINOPHIL", "BASOPHIL", "LYMPHOCYTE", "MONOCYTE", "IMMATURE_GRANULOCYTE",
        "ERYTHROBLAST", "BLAST", "PLATELET", "RBC"
    };
}
