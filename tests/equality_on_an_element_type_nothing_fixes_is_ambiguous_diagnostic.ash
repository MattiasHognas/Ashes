// expect-compile-error: Trait requirement 'Ashes.Trait.Eq(a)' is ambiguous because its type variable does not occur in the binding type.
// Nothing in the program fixes the element type of the empty lists drive conses, so comparing them is
// rejected, whatever type code generation takes for their layout.
let recursive drive i acc =
    if i == 0
    then (i, acc)
    else drive(i - 1)([] :: acc)

let same (n: Int) =
    match drive(n)([]) with
        | (_, acc) -> acc == acc

Ashes.IO.print(if same(2)
then "y"
else "n")
