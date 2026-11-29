// A tail-modulo-cons loop conses `(region, n)` of a matched record onto its own call. The tuple is
// built in the arena and copied onto the reference-counted heap for the cell, which takes its own
// reference to the record, so the duplicate the arena tuple held is released behind the copy.
// expect: A1,B2,C3,
type Region =
    | moduleName: Str
    | step: Int -> Int

let recursive keepAll (name: Str) (pairs: List((Region, Int))) =
    match pairs with
        | [] -> []
        | (region, n) :: tail -> (region, n + Ashes.Text.length(name)) :: keepAll(name)(tail)

let recursive names (pairs: List((Region, Int))) (acc: Str) =
    match pairs with
        | [] -> acc
        | (region, n) :: rest -> names(rest)(acc + region.moduleName + Ashes.Text.fromInt(n) + ",")

let region (name: Str) =
    Region(moduleName = name, step = given (x: Int) -> x)

let pairs = [(region("A"), 1), (region("B"), 2), (region("C"), 3)]

let recursive rounds (n: Int) (acc: Str) =
    if n == 0
    then acc
    else
        ""
        |> names(keepAll("")(pairs))
        |> rounds(n - 1)

""
|> rounds(4)
|> Ashes.IO.print
