// expect: head31000 head21000 head11000
// The returned element of a taken-over record settled behind the function's result copy is read
// after the cases it came from are released and after 1,000 further allocations.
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
            | (pattern, _, _) :: _ -> Some(pattern)
            | [] -> None)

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
        in
            match found with
                | Some(PVar(name)) -> name + Ashes.Text.fromInt(junk)
                | Some(_) -> "other"
                | None -> "none")

let recursive loop (n: Int) (acc: Str) =
    if n == 0
    then acc
    else loop(n - 1)(acc + probe(n) + " ")

""
|> loop(3)
|> Ashes.IO.print
