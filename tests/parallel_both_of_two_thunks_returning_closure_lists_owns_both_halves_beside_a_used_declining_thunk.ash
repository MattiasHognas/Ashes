// expect: used! 18 13 75 48 96 96 49 35001050000 1032
// `both` over two thunks each returning a list of closures, in a divide-and-conquer map: every
// thunk returns its own reference-counted copy of the list, so the pair is lowered as the tuple
// literal of the two applications and owns both halves. Beside it: an empty left or right half
// (the append returns the other list as it was handed), a half appended to itself, thunks over
// a borrowed list, a list beside a scalar on either side, 0, 1, 2 and 100,000 calls, and 1,000
// allocations before the last read. Beside a used declining thunk.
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

let emptyLeft (n: Int) =
    match Ashes.Task.Parallel.both(given (_u) -> mapG(adder)([]))(given (_u) -> mapG(adder)([n, n + 1])) with
        | (l, r) ->
            applyAll(plAppend(l)(r)) + applyAll(r) + applyAll(l)

let emptyRight (n: Int) =
    match Ashes.Task.Parallel.both(given (_u) -> mapG(adder)([n, 7]))(given (_u) -> mapG(adder)([])) with
        | (l, r) -> plAppend(l)(r)

let selfAppend (n: Int) =
    match Ashes.Task.Parallel.both(given (_u) -> mapG(adder)([n, n + 1, n + 2]))(given (_u) -> mapG(adder)([n])) with
        | (l, r) ->
            applyAll(plAppend(l)(l)) + applyAll(plAppend(r)(r)) + applyAll(l)

let selfAppendOut (n: Int) =
    match Ashes.Task.Parallel.both(given (_u) -> mapG(adder)([n, n + 1, n + 2]))(given (_u) -> mapG(adder)([n])) with
        | (l, _r) -> plAppend(l)(l)

let borrowed xs =
    match Ashes.Task.Parallel.both(given (_u) -> xs)(given (_u) -> xs) with
        | (l, r) ->
            applyAll(plAppend(l)(r)) + applyAll(xs)

let borrowedOut xs =
    match Ashes.Task.Parallel.both(given (_u) -> xs)(given (_u) -> plAppend(xs)(xs)) with
        | (l, r) -> plAppend(r)(l)

let own = [adder(10), adder(20)]

let leftList (n: Int) =
    match Ashes.Task.Parallel.both(given (_u) -> mapG(adder)([n, 2]))(given (_u) -> n * 2) with
        | (l, k) -> applyAll(l) + k

let rightList (n: Int) =
    match Ashes.Task.Parallel.both(given (_u) -> n * 2)(given (_u) -> mapG(adder)([n, 2])) with
        | (k, r) -> applyAll(r) + k

let recursive loop i n acc =
    if i >= n
    then acc
    else
        loop(i + 1)(n)(acc + applyAll(adders(i)) + leftList(i) + rightList(i))

let a = emptyLeft(3)

let b =
    4
    |> emptyRight
    |> applyAll

let c = selfAppend(5)

let d = selfAppendOut(6)

let e = borrowed(own)

let f = borrowedOut(own)

let small = loop(0)(0)(0) + loop(0)(1)(0) + loop(0)(2)(0)

let big = loop(0)(100000)(0)

let noise =
    []
    |> build(1000)
    |> plLength

Ashes.IO.print(usedThunk(0) + " " + Ashes.Text.fromInt(a) + " " + Ashes.Text.fromInt(b) + " " + Ashes.Text.fromInt(c) + " " + Ashes.Text.fromInt(applyAll(d)) + " " + Ashes.Text.fromInt(e) + " " + Ashes.Text.fromInt(applyAll(f)) + " " + Ashes.Text.fromInt(small) + " " + Ashes.Text.fromInt(big) + " " + Ashes.Text.fromInt(applyAll(own) + noise))
