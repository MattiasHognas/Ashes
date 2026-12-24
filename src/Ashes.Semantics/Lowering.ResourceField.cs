using Ashes.Frontend;

namespace Ashes.Semantics;

// A resource read out of a record's field (`shut(record.file)`, `(record.file, 1)`,
// `let file = record.file in ..`, `match record.opened with ..`) is still the record's. What closes
// it, keeps it or returns it takes it from the record, whose owner closed it a second time at its
// scope's end: the record's owner moves with it. A binding of the field, or a match over it, closes
// the resource at its end, unless the record is named elsewhere in its scope and may be read again:
// then nothing closes it (GRC_NO_RESOURCEFIELDMOVE).
public sealed partial class Lowering
{
    // The owner of the record a resource field is read from, or null for any other expression.
    private OwnershipInfo? OwnerOfResourceField(Expr expression)
    {
        if (expression is not Expr.QualifiedVar read
            || Environment.GetEnvironmentVariable("GRC_NO_RESOURCEFIELDMOVE") is not null
            || Lookup(read.Module) is null
            || LookupOwnedValue(read.Module) is not { IsResourceBearing: true, Type: { } type } owner
            || Prune(type) is not TypeRef.TNamedType { Symbol.Constructors: [{ } constructor] } record)
        {
            return null;
        }

        int index = constructor.DeclaringSyntax.FieldNames.ToList().IndexOf(read.Name);
        if (index < 0 || index >= constructor.Arity)
        {
            return null;
        }

        TypeRef field = Prune(InstantiateConstructorParameterType(constructor, index, record));
        return GetResourceTypeName(field) is not null || IsResourceBearing(field) ? owner : null;
    }

    private bool MarkResourceFieldMoved(Expr read)
    {
        if (OwnerOfResourceField(read) is not { } owner)
        {
            return false;
        }

        if (owner.IsDropped)
        {
            NoteLaterRelease(owner);
        }
        else
        {
            owner.ReleaseKind = ResourceReleaseKind.Moved;
        }

        return true;
    }

    // A field passed to a call that is lowered as its body moves as it would into the call: the
    // body's own name for it has no owner to move.
    private void MoveResourceFieldsIntoInlinedBody(IReadOnlyList<string> parameters, Expr body, List<Expr> arguments)
    {
        for (int index = 0; index < parameters.Count; index++)
        {
            if (arguments[index] is Expr.QualifiedVar && !ParamUsedOnlyAsBorrowRead(body, parameters[index]))
            {
                MarkResourceFieldMoved(arguments[index]);
            }
        }
    }

    // The owners of the records their scope names more than once, as a value or for a field.
    private readonly HashSet<OwnershipInfo> _reusedResourceRecords = new(ReferenceEqualityComparer.Instance);

    private void NoteReusedResourceRecord(OwnershipInfo owner, string name, Expr scope)
    {
        if (CountNameOccurrences(scope, name) + CountFieldReads(scope, name) > 1)
        {
            _reusedResourceRecords.Add(owner);
        }
    }

    private static int CountFieldReads(Expr expression, string record)
    {
        int count = expression is Expr.QualifiedVar read && string.Equals(read.Module, record, StringComparison.Ordinal) ? 1 : 0;
        _ = MapChildExpressions(expression, child =>
        {
            count += CountFieldReads(child, record);
            return child;
        });
        return count;
    }

    // Takes the resource a binding or a match reads from a field. True when nothing may close it
    // there either.
    private bool TakesResourceFieldLeavingItOpen(Expr read)
    {
        OwnershipInfo? owner = OwnerOfResourceField(read);
        return MarkResourceFieldMoved(read) && _reusedResourceRecords.Contains(owner!);
    }
}
