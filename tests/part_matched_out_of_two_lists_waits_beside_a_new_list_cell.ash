// expect: 3|31|6 5 4 3 2 1 0 |420|14|c b a |c;b,c;b;a,b;
// A loop walks two lists side by side by matching them as a pair and rebuilds each with a new cell in
// front of a matched part, as a depth-first walk with an explicit stack does. The references the new
// cells took to the parts are given back whether the second list is counted or stays in the arena beside
// a list that only grows, and for the cells behind a fresh head as well.
let recursive len xs acc =
    match xs with
        | [] -> acc
        | _ :: r -> len(r)(acc + 1)

let recursive drain (open: List(Int)) (pending: List(List(Int))) (order: List(Int)) =
    match (open, pending) with
        | (block :: openRest, [] :: pendingRest) -> drain(openRest)(pendingRest)(block :: order)
        | (block :: openRest, (_ :: more) :: pendingRest) -> drain(block :: openRest)(more :: pendingRest)(order)
        | _ -> order

let recursive walk (n: Int) (open: List(Int)) (pending: List(List(Int))) (order: List(Int)) =
    match (open, pending) with
        | (block :: openRest, [] :: pendingRest) -> walk(n)(openRest)(pendingRest)(block :: order)
        | (block :: openRest, (next :: more) :: pendingRest) ->
            if next > n
            then walk(n)(block :: openRest)(more :: pendingRest)(order)
            else walk(n)(next :: block :: openRest)([next * 2 + 1, next * 2 + 2] :: more :: pendingRest)(order)
        | _ -> order

let recursive summed (open: List(Int)) (pending: List(List(Int))) (n: Int) =
    match (open, pending) with
        | (block :: openRest, [] :: pendingRest) -> summed(openRest)(pendingRest)(n + block)
        | (block :: openRest, (next :: more) :: pendingRest) ->
            if next > 20
            then summed(block :: openRest)(more :: pendingRest)(n)
            else summed(next :: block :: openRest)([next * 2, next * 2 + 1] :: more :: pendingRest)(n)
        | _ -> n

let kids n =
    if n > 3
    then []
    else [n * 2, n * 2 + 1]

let recursive numbered (roots: List(Int)) (open: List(Int)) (pending: List(List(Int))) (clock: Int) =
    match (open, pending) with
        | (_ :: openRest, [] :: pendingRest) -> numbered(roots)(openRest)(pendingRest)(clock + 1)
        | (block :: openRest, (child :: more) :: pendingRest) -> numbered(roots)(child :: block :: openRest)(kids(child) :: more :: pendingRest)(clock + 1)
        | _ ->
            match roots with
                | [] -> clock
                | root :: rest -> numbered(rest)([root])([kids(root)])(clock + 1)

let recursive texts (open: List(Str)) (pending: List(List(Str))) (order: List(Str)) =
    match (open, pending) with
        | (block :: openRest, [] :: pendingRest) -> texts(openRest)(pendingRest)(block :: order)
        | (block :: openRest, (_ :: more) :: pendingRest) -> texts(block :: openRest)(more :: pendingRest)(order)
        | _ -> order

let recursive kept (open: List(Int)) (pending: List(List(Str))) (seen: List(List(Str))) =
    match (open, pending) with
        | (_ :: openRest, [] :: pendingRest) -> kept(openRest)(pendingRest)(seen)
        | (block :: openRest, (next :: more) :: pendingRest) -> kept(block :: openRest)(more :: pendingRest)((next :: more) :: seen)
        | _ -> seen

let recursive numbers (xs: List(Int)) (acc: Str) =
    match xs with
        | [] -> acc
        | x :: r -> numbers(r)(acc + Ashes.Text.fromInt(x) + " ")

let recursive joined (xs: List(Str)) (by: Str) (acc: Str) =
    match xs with
        | [] -> acc
        | x :: r ->
            joined(r)(by)(if acc == ""
            then x
            else acc + by + x)

let recursive groups (xs: List(List(Str))) (acc: Str) =
    match xs with
        | [] -> acc
        | x :: r -> groups(r)(acc + joined(x)(",")("") + ";")

let name (n: Int) (t: Str) =
    if n > 100
    then "never"
    else t

Ashes.IO.print(Ashes.Text.fromInt(len(drain([1, 2, 3])([[1, 2], [3], []])([]))(0)) + "|" + Ashes.Text.fromInt(len(walk(30)([0])([[1, 2]])([]))(0)) + "|" + numbers(drain([0, 1, 2, 3, 4, 5, 6])([[1], [2, 3], [], [4], [], [5, 6], []])([]))("") + "|" + Ashes.Text.fromInt(summed([1])([[1, 2, 3]])(0)) + "|" + Ashes.Text.fromInt(numbered([1])([])([])(0)) + "|" + joined(texts([name(1)("a"), name(2)("b"), name(3)("c")])([[name(4)("x"), "y"], [], ["z"]])([]))(" ")("") + " |" + groups(kept([1, 2])([[name(1)("a"), "b"], [name(2)("b"), "c"]])([]))(""))
