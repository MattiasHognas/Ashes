// expect: @104a4::rest=g4 e=none 0|@103a3::rest=g3 e=none 0|@102a2::rest=g2 e=none 0|@101a1::rest=g1 e=none 0|
// The cases handed to a generic recursive group's copy are a fresh list released right after the
// call; the expansion keeps their guards and is read only after 1,000 further allocations.
import Ashes.Collection.List.reverse
type Pattern =
    | PVar(Str)
    | PCons(Pattern, Pattern)
    | PAt(Int, Pattern)

let recursive describe (pattern: Pattern) =
    match pattern with
        | PVar(name) -> name
        | PCons(head, tail) -> describe(head) + "::" + describe(tail)
        | PAt(s, inner) -> "@" + Ashes.Text.fromInt(s) + describe(inner)

let recursive copyPattern pattern =
    match pattern with
        | PAt(s, inner) ->
            inner
            |> copyPattern
            |> PAt(s + 100)
        | PCons(head, tail) ->
            tail
            |> copyPattern
            |> PCons(copyPattern(head))
        | other -> other

let recursive expandCases cases acc =
    match cases with
        | [] -> reverse(acc)
        | (pattern, guard) :: rest ->
            acc
            |> pushOne(copyPattern(pattern))(guard)
            |> expandCases(rest)
and pushOne p g acc = (p, g) :: acc

let recursive noise (k: Int) acc =
    if k == 0
    then acc
    else noise(k - 1)("n" + Ashes.Text.fromInt(k) :: acc)

let recursive lengthOf items (acc: Int) =
    match items with
        | [] -> acc
        | _ :: rest -> lengthOf(rest)(acc + 1)

let recursive describeAll pairs =
    match pairs with
        | [] -> ""
        | (pattern, guard) :: rest -> describe(pattern) + "=" + guard + " " + describeAll(rest)

let makeCases (n: Int) =
    [(PVar("rest")
    |> PCons(PVar("a" + Ashes.Text.fromInt(n)))
    |> PAt(n), "g" + Ashes.Text.fromInt(n)), (PVar("e"), "none")]

let probe (n: Int) =
    (let expanded =
        expandCases(makeCases(n))([])
    in
        let junk =
            lengthOf(noise(1000)([]))(0)
        in describeAll(expanded) + Ashes.Text.fromInt(junk - 1000))

let recursive loop (n: Int) (acc: Str) =
    if n == 0
    then acc
    else loop(n - 1)(acc + probe(n) + "|")

""
|> loop(4)
|> Ashes.IO.print
