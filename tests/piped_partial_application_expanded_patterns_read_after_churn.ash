// expect: v1,w1,v2,w2,v3,w3, 1000
// A lambda piped a partial application of a list-expanding loop calls it with the remaining arguments;
// the patterns its arena result took over stay valid after that result is copied and the arena reused.
type Pat =
    | PAt(Int, Pat)
    | PEmpty
    | PVar(Str)

let recursive expand pattern environment =
    match pattern with
        | PAt(_span, inner) -> expand(inner)(environment)
        | other -> [other]

let recursive expandedArms patterns body guard acc =
    match patterns with
        | [] -> acc
        | pattern :: rest -> expandedArms(rest)(body)(guard)((pattern, body, guard) :: acc)

let recursive expandCases cases environment acc =
    match cases with
        | [] -> Ashes.Collection.List.reverse(acc)
        | (pattern, body, guard) :: rest ->
            acc
            |> expandedArms(expand(pattern)(environment))(body)(guard)
            |> expandCases(rest)(environment)

let recursive build n acc =
    if n == 0
    then acc
    else build(n - 1)((PAt(n)(PVar("v" + Ashes.Text.fromInt(n))), n, Some(n)) :: (PVar("w" + Ashes.Text.fromInt(n)), n, None) :: acc)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("x" + Ashes.Text.fromInt(n) :: acc)

let recursive names xs =
    match xs with
        | [] -> ""
        | (PVar(s), _, _) :: rest -> s + "," + names(rest)
        | _ :: rest -> "?," + names(rest)

let result =
    []
    |> build(3)
    |> expandCases
    |> (given (expanded) -> expanded(["env"])([]))

let junk = churn(1000)([])

let recursive len xs =
    match xs with
        | [] -> 0
        | _ :: rest -> 1 + len(rest)

Ashes.IO.print(names(result) + " " + Ashes.Text.fromInt(len(junk)))
