// expect: used! 8 12q12q 12 83 405 25012150000 1130
// `both` over a thunk parameter whose result type is not known where the call is lowered
// (`pairOf t = both(t)(t)`, the pair read afterwards): it runs sequentially, so it is the tuple
// literal of the two applications, each asking its callee as a hand-written application does,
// and the pair's parts keep the type of the thunk's result. The thunks return scalars, fresh
// strings, a borrowed string, closures, fresh and borrowed lists of closures; 0, 1, 2 and
// 100,000 iterations, and pairs read after 1,000 further allocations. Beside a used declining thunk.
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

let pairOf t = Ashes.Task.Parallel.both(t)(t)

let pairOf2 t u = Ashes.Task.Parallel.both(t)(u)

let sumBoth t =
    match Ashes.Task.Parallel.both(t)(t) with
        | (l, r) -> applyAll(l) + applyAll(r)

let lenBoth t =
    match Ashes.Task.Parallel.both(t)(t) with
        | (l, r) -> Ashes.Text.byteLength(l) + Ashes.Text.byteLength(r)

let mixed t (n: Int) =
    match Ashes.Task.Parallel.both(t)(given (_u) -> n * 3) with
        | (l, k) -> applyAll(l) + k

let mixedRight t (n: Int) =
    match Ashes.Task.Parallel.both(given (_u) -> n * 3)(t) with
        | (k, r) -> applyAll(r) + k

let own = [adder(10), adder(20)]

let str = "ab" + Ashes.Text.fromInt(7)

let recursive loop i n acc =
    if i >= n
    then acc
    else
        loop(i + 1)(n)(acc + sumBoth(given (_u) -> mapG(adder)([i, 5, 6])) + sumBoth(given (_u) -> own) + mixedRight(given (_u) -> own)(i))

let ints =
    match pairOf(given (_u) -> 4) with
        | (a, b) -> a + b

let strs =
    match pairOf(given (_u) -> Ashes.Text.fromInt(12) + "q") with
        | (a, b) -> a + b

let lists =
    match pairOf2(given (_u) -> build(3)([]))(given (_u) -> mapG(adder)([1, 2, 3])) with
        | (a, b) -> plLength(a) + applyAll(b)

let fns =
    match pairOf(given (_u) -> adder(40)) with
        | (f, g) -> f(1) + g(2)

let borrowedPair =
    pairOf(given (_u) -> own)

let freshPair =
    pairOf(given (_u) -> mapG(adder)([7, 8]))

let small =
    loop(0)(0)(0) + loop(0)(1)(0) + loop(0)(2)(0) + lenBoth(given (_u) -> Ashes.Text.fromInt(12) + "x") + lenBoth(given (_u) -> str) + mixed(given (_u) -> mapG(adder)([3, 2]))(3)

let big = loop(0)(100000)(0)

let noise =
    []
    |> build(1000)
    |> plLength

let late =
    match (borrowedPair, freshPair) with
        | ((a, b), (c, d)) -> applyAll(a) + applyAll(b) + applyAll(c) + applyAll(d) + applyAll(own)

Ashes.IO.print(usedThunk(0) + " " + Ashes.Text.fromInt(ints) + " " + strs + " " + Ashes.Text.fromInt(lists) + " " + Ashes.Text.fromInt(fns) + " " + Ashes.Text.fromInt(small) + " " + Ashes.Text.fromInt(big) + " " + Ashes.Text.fromInt(late + noise))
