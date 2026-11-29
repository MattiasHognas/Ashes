// expect: 9
// A loop over match cases hands each expanded pattern list to a helper whose arena tuples take the
// patterns over. The loop returns through the selector-imported reverse, which the ownership analysis
// resolves to the shipped function, so the caller proves the record and releases every pattern.
import Ashes.Collection.List.reverse
type Pattern =
    | PatternVar(Str)
    | PatternWildcard
    | PatternCons(Pattern, Pattern)

let recursive build (n: Int) acc =
    if n == 0
    then acc
    else build(n - 1)(PatternCons(PatternVar("v" + Ashes.Text.fromInt(n)))(PatternWildcard) :: acc)

let expand pattern (k: Int) =
    match pattern with
        | PatternCons(_, _) -> build(k)([])
        | other -> [other]

let recursive coverageExpandedArms patterns body guard acc =
    match patterns with
        | [] -> acc
        | pattern :: rest -> coverageExpandedArms(rest)(body)(guard)((pattern, body, guard) :: acc)

let recursive coverageExpandCases cases (k: Int) acc =
    match cases with
        | [] -> reverse(acc)
        | (pattern, body, guard) :: rest ->
            acc
            |> coverageExpandedArms(expand(pattern)(k))(body)(guard)
            |> coverageExpandCases(rest)(k)

let probe (n: Int) =
    (let cases = [(PatternWildcard, n, None), (PatternCons(PatternVar("item" + Ashes.Text.fromInt(n % 3)))(PatternVar("rest")), n + 1, None)]
    in
        []
        |> coverageExpandCases(cases)(2)
        |> Ashes.Collection.List.length)

let recursive loop (n: Int) (acc: Int) =
    if n == 0
    then acc
    else loop(n - 1)(acc + probe(n))

0
|> loop(3)
|> Ashes.Text.fromInt
|> Ashes.IO.print
