// expect: 1720 1720 2320 271 96
// A local function without annotations whose every application is at Int: the closures it yields
// are kept in lists (by a parallel map, by an ordinary map, by a loop), applied after a thousand
// further allocations and released with their lists. One is applied directly, one also from a
// closure that captured it, one adds nothing and only pairs its arguments.
import Ashes.Task.Parallel
let show (n: Int) = Ashes.Text.fromInt(n) + " "

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let make (tag: Str) =
    (let pairUp x = (x + x, tag)
    in pairUp)

let sel (i: Int) = i * 37 % 150 + 2

let recursive sels (i: Int) (acc: List(Int)) =
    if i <= 0
    then acc
    else sels(i - 1)(sel(i) :: acc)

let recursive total (hs: List(Int -> Int)) (acc: Int) =
    match hs with
        | [] -> acc
        | h :: rest -> total(rest)(acc + h(1))

let pick (u: Int) =
    (let l = make("t" + Ashes.Text.fromInt(u))
    in
        let f n =
            given (acc) ->
                match l(n) with
                    | (v, t) -> acc + v
        in f(u))

let pickEither (u: Int) =
    (let l = make("t" + Ashes.Text.fromInt(u))
    in
        let f n =
            given (acc) ->
                match l(n) with
                    | (v, t) ->
                        if Ashes.Text.byteLength(t) > 1
                        then acc + v
                        else acc
        in
            if u > 100
            then f(u)
            else
                given (acc) -> f(u)(acc) + 100)

let paired (u: Int) =
    (let t = "p" + Ashes.Text.fromInt(u)
    in
        let f n =
            given (x) ->
                match (n, x, t) with
                    | (a, b, s) -> a + b + Ashes.Text.byteLength(s)
        in f(u % 7))

let recursive collect (i: Int) (acc: List(Int -> Int)) =
    if i <= 0
    then acc
    else collect(i - 1)(paired(i) :: acc)

let viaWorkers =
    []
    |> sels(10)
    |> Ashes.Task.Parallel.map(pick)

let viaMap =
    []
    |> sels(10)
    |> Ashes.Collection.List.map(pick)

let viaEither =
    []
    |> sels(10)
    |> Ashes.Collection.List.map(pickEither)

let viaLoop = collect(40)([])

let noise = churn(1000)([])

Ashes.IO.print(show(total(viaWorkers)(0)) + show(total(viaMap)(0)) + show(total(viaEither)(0)) + show(total(viaLoop)(0)) + Ashes.Text.fromInt(Ashes.Collection.List.length(noise) % 904))
