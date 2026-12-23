// expect: 18712 11832 313 685 ;1000 4142 1000 3582 4142
// A closure made in a function a parallel worker may run is copied onto the counted heap beside a
// string it captured in the arena. Workers build, keep and apply such closures (the sums of the
// first two maps), and a map whose function yields one runs on the forking thread: its closures
// are read after the join, 1,000 allocations and one more map, and once more at the end.
// The last two maps leak 7 cells per closure: the local `f n` of `pick` has no annotation, so its
// closure's open type declines `Int -> Int` as counted data, and the lists keep closures nothing
// releases; see FUTURE_FEATURES.
import Ashes.Task.Parallel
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

let apply (h: Int -> Int) =
    (let k = noise(1000)
    in h(1) + k - 1000)

let show (n: Int) = Ashes.Text.fromInt(n) + " "

let sel (i: Int) = i * 37 % 150 + 2

let recursive sels (i: Int) (acc: List(Int)) =
    if i <= 0
    then acc
    else sels(i - 1)(sel(i) :: acc)

let viaA (u: Int) =
    (let w = noise(30)
    in
        let h = pick(u + w - 30)
        in h)

let viaB (u: Int) =
    (let w = noise(40)
    in
        let h = viaA(u + w - 40)
        in h)

let recursive build (u: Int) (k: Int) (acc: List(Int -> Int)) =
    if k <= 0
    then acc
    else build(u)(k - 1)(viaA(u + k * 31) :: acc)

let recursive total (hs: List(Int -> Int)) (acc: Int) =
    match hs with
        | [] -> acc
        | h :: rest -> total(rest)(acc + h(1))

let scoped (u: Int) =
    (let r =
        let h = pick(u)
        in
            let z = noise(100)
            in
                if z == 100
                then h
                else viaA(u)
    in
        let q = noise(1000)
        in r(1) + q - 1000)

let wk (u: Int) =
    (let kept = build(u)(4)([])
    in
        let a =
            apply(viaA(u)) + apply(viaB(u)) + scoped(u)
        in
            let n = noise(1000)
            in a + total(kept)(0) + n - 1000)

let recursive sum (xs: List(Int)) (acc: Int) =
    match xs with
        | [] -> acc
        | x :: rest -> sum(rest)(acc + x)

let first =
    []
    |> sels(60)
    |> Ashes.Task.Parallel.map(wk)

let second =
    []
    |> sels(40)
    |> Ashes.Task.Parallel.map(wk)

let sel2 (i: Int) = i * 53 % 170 + 2

let recursive sels2 (i: Int) (acc: List(Int)) =
    if i <= 0
    then acc
    else sels2(i - 1)(sel2(i) :: acc)

let worker (u: Int) =
    (let w = noise(30)
    in pick(u + w - 30))

let worker2 (u: Int) =
    (let w = noise(45)
    in pick(u + w - 45))

let hs =
    []
    |> sels(60)
    |> Ashes.Task.Parallel.map(worker)

let n1 = noise(1000)

let hs2 =
    []
    |> sels2(60)
    |> Ashes.Task.Parallel.map(worker2)

let n2 = noise(1000)

Ashes.IO.print(show(sum(first)(0)) + show(sum(second)(0)) + show(wk(12)) + show(wk(1)) + ";" + show(n1) + show(total(hs)(0)) + show(n2) + show(total(hs2)(0)) + show(total(hs)(0)))
