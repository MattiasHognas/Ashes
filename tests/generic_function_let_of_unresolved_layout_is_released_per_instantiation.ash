// expect: head31000 head21000 head11000
// A generic function binds a let whose list of tuples holds its generic arm parts; each
// instantiation releases it, and the result is read after 1,000 further allocations.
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

let recursive count xs =
    match xs with
        | [] -> 0
        | _ :: rest -> 1 + count(rest)

let makeCases (n: Int) = [(PAt(n)(PVar("head" + Ashes.Text.fromInt(n))), 1, Some(n)), (PVar("v" + Ashes.Text.fromInt(n)), 2, None), (PEmpty, 3, Some(0))]

let firstPattern cases environment =
    (let expanded = expandCases(cases)(environment)([])
    in
        match expanded with
            | (PVar(name), _, _) :: _ -> name
            | _ :: _ -> "x"
            | [] -> "n")

let recursive noise (k: Int) acc =
    if k == 0
    then acc
    else noise(k - 1)(PVar("noise" + Ashes.Text.fromInt(k)) :: acc)

let recursive size (xs: List(Pat)) (n: Int) =
    match xs with
        | [] -> n
        | _ :: rest -> size(rest)(n + 1)

let probe (n: Int) =
    (let found =
        firstPattern(makeCases(n))(["env"])
    in
        let junk =
            size(noise(1000)([]))(0)
        in found + Ashes.Text.fromInt(junk))

let recursive loop (n: Int) (acc: Str) =
    if n == 0
    then acc
    else loop(n - 1)(acc + probe(n) + " ")

""
|> loop(3)
|> Ashes.IO.print
