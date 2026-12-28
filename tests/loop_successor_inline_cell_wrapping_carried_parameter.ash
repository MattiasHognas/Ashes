// expect: t900|t900|t900|t900|
// A loop whose successor arms each build a cell inline around the carried parameter (`Box(st) ::
// acc`) collects the construction's read of the parameter like a let-carried cell's: the back edge
// copies the cell and the arena source's reference is accounted for, one live cell less per round.

type Box =
    | Box(Str)

let recursive labels (xs: List(Box)) =
    match xs with
        | [] -> ""
        | Box(s) :: rest -> s + "|" + labels(rest)

let recursive boxUp (i: Int) (n: Int) (st: Str) (acc: List(Box)) =
    if i == n
    then Box(st) :: acc
    else boxUp(i + 1)(n)(st)(Box(st) :: acc)

[]
|> boxUp(0)(3)("t900")
|> labels
|> Ashes.IO.print
