// expect: 1101,1207,1213,47674;1202,1308,1314,11015
// A loop whose closure parameter is replaced each round by a call's counted closure, which on
// some rounds is also consed onto a list parameter or stored in a pair parameter that later
// rounds hand on unchanged. The reference kept for the closure parameter must outlive the round
// that replaces it while the list or the pair still holds the closure, and each closure neither
// holds is released: the call's slot kept a closure for one more iteration only. The loops run
// 0, 1, 2 and 100,000 rounds, and the kept closures are applied after 1,000 further allocations.
let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let make (tag: Str) =
    (let pairUp x = (x + x, tag)
    in pairUp)

let pick (u: Int) =
    (let l = make("t" + Ashes.Text.fromInt(u))
    in
        let f n =
            given (acc) ->
                match l(n) with
                    | (v, t) ->
                        if Ashes.Text.byteLength(t) == 3
                        then acc + v
                        else acc
        in
            if u > 1
            then f(u)
            else
                given (acc) -> f(1)(acc) + 100)

let noise (n: Int) =
    []
    |> churn(n)
    |> Ashes.Collection.List.length

let recursive total (hs: List(Int -> Int)) (acc: Int) =
    match hs with
        | [] -> acc
        | h :: rest -> total(rest)((acc + h(1)) % 100000)

let recursive keep (i: Int) (c: Int -> Int) (cs: List(Int -> Int)) (acc: Int) =
    if i <= 0
    then
        acc + c(1) + total(cs)(noise(1000))
    else
        let n = pick(i)
        in
            keep(i - 1)(n)(if i % 3 == 0
            then n :: cs
            else cs)((acc + c(1) + noise(5)) % 100000)

let recursive pairKeep (i: Int) (c: Int -> Int) (p: (Int -> Int, Int)) (acc: Int) =
    if i <= 0
    then
        match p with
            | (g, k) -> acc + c(1) + g(k) + noise(1000)
    else
        let n = pick(i)
        in
            pairKeep(i - 1)(n)(if i % 4 == 0
            then (n, i % 50)
            else p)((acc + c(1) + noise(5)) % 100000)

let start =
    given (x: Int) -> x + 100

Ashes.IO.print(Ashes.Text.fromInt(keep(0)(start)([])(0)) + "," + Ashes.Text.fromInt(keep(1)(start)([])(0)) + "," + Ashes.Text.fromInt(keep(2)(start)([])(0)) + "," + Ashes.Text.fromInt(keep(100000)(start)([])(0)) + ";" + Ashes.Text.fromInt(pairKeep(0)(start)((start, 1))(0)) + "," + Ashes.Text.fromInt(pairKeep(1)(start)((start, 1))(0)) + "," + Ashes.Text.fromInt(pairKeep(2)(start)((start, 1))(0)) + "," + Ashes.Text.fromInt(pairKeep(100000)(start)((start, 1))(0)))
