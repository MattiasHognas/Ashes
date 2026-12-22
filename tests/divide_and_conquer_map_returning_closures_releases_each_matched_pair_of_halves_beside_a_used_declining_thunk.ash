// expect: used! 3544500 23 151
// A divide-and-conquer map over functions returning closures, each half made by a thunk of
// `Ashes.Task.Parallel.both` and the halves appended in the arm that matched the pair: the arm kept
// the pair for the rest of the program, because a closure of the appended list may read it, so every
// level left both halves live. The pair waits in a slot of the function and is released behind its
// result, over many rounds and beside results of other types. Beside a used declining thunk.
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

let leftList (n: Int) =
    match Ashes.Task.Parallel.both(given (_u) -> mapG(adder)([n, 2]))(given (_u) -> n * 2) with
        | (l, k) -> applyAll(l) + k

let rightList (n: Int) =
    match Ashes.Task.Parallel.both(given (_u) -> n * 2)(given (_u) -> mapG(adder)([n, 2])) with
        | (k, r) -> applyAll(r) + k

let leftListOut (n: Int) =
    match Ashes.Task.Parallel.both(given (_u) -> mapG(adder)([n, 2]))(given (_u) -> Ashes.Text.fromInt(n)) with
        | (l, _s) -> l

let namedThunk _u = mapG(adder)([4, 5, 6])

let viaParam t =
    match Ashes.Task.Parallel.both(t)(namedThunk) with
        | (l, r) -> applyAll(l) + applyAll(r)

let recursive loop i n acc =
    if i >= n
    then acc
    else
        loop(i + 1)(n)(acc + leftList(i) + rightList(i) + applyAll(leftListOut(i)) + viaParam(namedThunk))

let top =
    Ashes.Task.Parallel.both(given (_u) -> mapG(adder)([1, 2]))(namedThunk)

let topSum =
    match top with
        | (l, r) -> applyAll(l) + applyAll(r)

Ashes.IO.print(usedThunk(0) + " " + Ashes.Text.fromInt(loop(0)(1000)(0)) + " " + Ashes.Text.fromInt(topSum) + " " + Ashes.Text.fromInt(loop(0)(0)(0) + loop(0)(1)(0) + loop(0)(2)(0)))
