// expect: used! <v-long-enough-1/head-long-enough-1/|;<v-long-enough-2/head-long-enough-2/|<v-long-enough-3/head-long-enough-3/|;108;<v-long-enough-4/head-long-enough-4/|<q4|;<v-long-enough-5/head-long-enough-5/|<v-long-enough-1/head-long-enough-1/|;1000
// A function conses the closure a call returned onto its list parameter; each caller takes the counted
// cell over, and the lists are read after 1,000 further allocations. Beside a used generic thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let recursive render xs =
    match xs with
        | [] -> ""
        | s :: rest -> s + "/" + render(rest)

let makeCases (n: Int) = ["head-long-enough-" + Ashes.Text.fromInt(n), "v-long-enough-" + Ashes.Text.fromInt(n)]

let renderer cases environment =
    (let expanded = Ashes.Collection.List.reverse(cases)
    in
        given (prefix) -> prefix + render(expanded))

let recursive callAll fs =
    match fs with
        | [] -> ""
        | f :: rest -> f("<") + "|" + callAll(rest)

let one (n: Int) acc =
    renderer(makeCases(n))(["a"]) :: acc

let recursive many (n: Int) acc =
    if n == 0
    then acc
    else
        acc
        |> one(n)
        |> many(n - 1)

let recursive count fs =
    match fs with
        | [] -> 0
        | f :: rest ->
            Ashes.Text.byteLength(f("<")) + count(rest)

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) + "-filler-filler-filler" :: acc)

let local (n: Int) =
    (let s = "q" + Ashes.Text.fromInt(n)
    in
        one(n)([given (p) -> p + s]))

let a = one(1)([])

let b =
    []
    |> one(3)
    |> one(2)

let c = many(3)([])

let d = local(4)

let e = one(5)(a)

let noise = churn(1000)([])

Ashes.IO.print(callAll(a) + ";" + callAll(b) + ";" + Ashes.Text.fromInt(count(c)) + ";" + callAll(d) + ";" + callAll(e) + ";" + Ashes.Text.fromInt(noise))
