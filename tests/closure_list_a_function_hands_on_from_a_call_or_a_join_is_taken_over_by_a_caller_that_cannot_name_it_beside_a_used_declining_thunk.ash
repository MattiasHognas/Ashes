// expect: used! 45 15 79 96 3158 0 155 267 30011800019 32
// A function returning a list of closures as a reference-counted value of its own (another
// function's such result handed on as it is, or a join whose other arm is the empty list or a
// borrowed list retained to match) is called through a closure parameter: the caller cannot name
// it, asks for the whole result, and takes the reference over instead of retaining it. Beside
// it: a pass-through of a borrowed list, 0, 1, 2 and 100,000 iterations, and results read after
// 1,000 further allocations. Beside a used declining thunk.
import Ashes.Task.Parallel
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive plLength xs =
    match xs with
        | [] -> 0
        | _h :: t -> 1 + plLength(t)

let recursive plTake xs n =
    if n <= 0
    then []
    else
        match xs with
            | [] -> []
            | h :: t -> h :: plTake(t)(n - 1)

let recursive plDrop xs n =
    if n <= 0
    then xs
    else
        match xs with
            | [] -> []
            | _h :: t -> plDrop(t)(n - 1)

let recursive plAppend xs ys =
    match xs with
        | [] -> ys
        | h :: t -> h :: plAppend(t)(ys)

let recursive mapG f xs =
    match xs with
        | [] -> []
        | h :: [] -> f(h) :: []
        | _ ->
            let half = plLength(xs) / 2
            in
                match Ashes.Task.Parallel.both(given (_u) ->
                    half
                    |> plTake(xs)
                    |> mapG(f))(given (_u) ->
                    half
                    |> plDrop(xs)
                    |> mapG(f)) with
                    | (leftRes, rightRes) -> plAppend(leftRes)(rightRes)

let recursive applyAll gs =
    match gs with
        | [] -> 0
        | g :: rest -> g(1) + applyAll(rest)

let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let adder (n: Int) =
    given (y: Int) -> y + n

let adders n = mapG(adder)([1, 2, n])

let id xs = xs

let fresh (n: Int) = mapG(adder)([n, n + 1, n + 2])

let viaFresh (n: Int) = fresh(n)

let joined (c: Bool) (n: Int) =
    if c
    then fresh(n)
    else []

let joinedBorrow (c: Bool) xs (n: Int) =
    if c
    then fresh(n)
    else xs

let passes xs (_u: Int) = id(xs)

let call2 t =
    match (t(0), t(1)) with
        | (l, r) -> applyAll(l) + applyAll(r)

let call1 t (n: Int) =
    n
    |> t
    |> applyAll

let keep t (n: Int) =
    (let l = t(n)
    in
        let k =
            []
            |> build(1000)
            |> plLength
        in applyAll(l) + k + applyAll(l))

let own = [adder(10), adder(20)]

let recursive loop i n acc =
    if i >= n
    then acc
    else
        loop(i + 1)(n)(acc + call2(viaFresh) + call1(fresh)(i) + call2(joined(i > 1)) + call2(joinedBorrow(i > 0)(own)) + call2(passes(own)) + call1(given (k) -> fresh(k))(i))

let a =
    call2(viaFresh) + call2(fresh) + call2(given (k) -> viaFresh(k))

let b =
    call2(joined(true)) + call2(joined(false))

let c =
    call2(joinedBorrow(true)(own)) + call2(joinedBorrow(false)(own))

let d =
    call2(passes(own)) + call1(passes(own))(0)

let e =
    keep(viaFresh)(3) + keep(passes(own))(3) + keep(joinedBorrow(false)(own))(3)

Ashes.IO.print(usedThunk(0) + " " + Ashes.Text.fromInt(a) + " " + Ashes.Text.fromInt(b) + " " + Ashes.Text.fromInt(c) + " " + Ashes.Text.fromInt(d) + " " + Ashes.Text.fromInt(e) + " " + Ashes.Text.fromInt(loop(0)(0)(0)) + " " + Ashes.Text.fromInt(loop(0)(1)(0)) + " " + Ashes.Text.fromInt(loop(0)(2)(0)) + " " + Ashes.Text.fromInt(loop(0)(100000)(0)) + " " + Ashes.Text.fromInt(applyAll(own)))
