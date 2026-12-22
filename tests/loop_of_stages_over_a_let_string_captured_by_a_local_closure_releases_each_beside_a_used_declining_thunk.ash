// expect: used! s1%3 8 8 1000
// The declining helper is used: called once, its result printed before the rest.
// A loop collects curried stages whose local closure captured a let string of each call, and
// another applies a fresh stage every iteration; the stages are read after 1,000 further allocations.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) + "-filler-filler-filler" :: acc)

let recursive renderList (xs: List(Str)) =
    match xs with
        | [] -> ""
        | s :: rest -> s + "/" + renderList(rest)

let apply (f: Str -> Str) (k: Int) =
    given (x: Int) ->
        x + k
        |> Ashes.Text.fromInt
        |> f

let pairH (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "%"
            | [] -> "none"
    in
        let h =
            given (y) -> tag + y
        in
            let mk (k: Int) (y: Int) =
                given (x) ->
                    x + k + y
                    |> Ashes.Text.fromInt
                    |> h
            in mk(1))

let recursive stages (n: Int) (acc: List(Int -> Int -> Str)) =
    if n == 0
    then acc
    else stages(n - 1)(pairH(["s" + Ashes.Text.fromInt(n)]) :: acc)

let recursive applyAll (gs: List(Int -> Int -> Str)) (acc: Int) =
    match gs with
        | [] -> acc
        | g :: rest ->
            applyAll(rest)(acc + Ashes.Text.length(g(2)(3)))

let recursive callEach (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        callEach(n - 1)(acc + Ashes.Text.length(pairH(["c" + Ashes.Text.fromInt(n)])(1)(2)))

let gs = stages(2)([])

let count = churn(1000)([])

let firstOf =
    match gs with
        | g :: _ -> g(1)(1)
        | [] -> "empty"

Ashes.IO.print(firstOf + " " + Ashes.Text.fromInt(applyAll(gs)(0)) + " " + Ashes.Text.fromInt(callEach(2)(0)) + " " + Ashes.Text.fromInt(count))
