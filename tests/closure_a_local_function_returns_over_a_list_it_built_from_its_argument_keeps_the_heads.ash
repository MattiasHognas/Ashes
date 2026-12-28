// expect: <1head-1v-1<1head-2v-2 2784 1000
// A local function builds a list from the parts of its argument (`let expanded = expandCases(cases)
// (environment)([])`) and returns a closure that reads it. The heads are taken over from the
// argument's list. They live as long as the closure, which a loop of the enclosing function keeps
// in a list and applies after further allocations; that the enclosing function itself returns only
// a text says nothing about them.
type Pat =
    | PAt(Int, Pat)
    | PVar(Str)

let recursive expand pattern environment =
    match pattern with
        | PAt(_span, inner) -> expand(inner)(environment)
        | other -> [other]

let recursive expandedArms patterns body acc =
    match patterns with
        | [] -> acc
        | pattern :: rest -> expandedArms(rest)(body)((pattern, body) :: acc)

let recursive expandCases cases environment acc =
    match cases with
        | [] -> Ashes.Collection.List.reverse(acc)
        | (pattern, body) :: rest ->
            acc
            |> expandedArms(expand(pattern)(environment))(body)
            |> expandCases(rest)(environment)

let recursive render xs =
    match xs with
        | [] -> ""
        | (pattern, body) :: rest ->
            match pattern with
                | PVar(name) -> name + render(rest)
                | PAt(_, _) -> "at" + render(rest)

let makeCases (n: Int) = [(PAt(n)(PVar("head-" + Ashes.Text.fromInt(n))), 1), (PVar("v-" + Ashes.Text.fromInt(n)), 2)]

let recursive applied fs (acc: Str) =
    match fs with
        | [] -> acc
        | f :: rest -> applied(rest)(acc + f("<"))

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)(Ashes.Text.fromInt(n) + "-filler" :: acc)

let rendered (count: Int) =
    (let tag = Ashes.Text.fromInt(1)
    in
        let rendererOf cases environment =
            let expanded = expandCases(cases)(environment)([])
            in
                given (prefix) -> prefix + tag + render(expanded)
        in
            let recursive collect (n: Int) acc =
                if n == 0
                then acc
                else
                    let stage =
                        n
                        |> makeCases
                        |> rendererOf
                    in collect(n - 1)(stage(["a"]) :: acc)
            in
                let closures = collect(count)([])
                in
                    let junk = churn(1000)([])
                    in (applied(closures)(""), Ashes.Collection.List.length(junk)))

Ashes.IO.print(match (rendered(2), rendered(200)) with
    | ((few, _), (many, made)) ->
        few + " " + Ashes.Text.fromInt(Ashes.Text.byteLength(many)) + " " + Ashes.Text.fromInt(made))
