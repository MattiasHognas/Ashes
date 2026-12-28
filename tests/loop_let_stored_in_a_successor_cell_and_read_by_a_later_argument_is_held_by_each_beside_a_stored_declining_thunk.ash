// expect: used!0,0/1000 0,0/1000 0,0/1000 0,0/1000 0,0/1000 0,0/1000|0,0/1000 0,0/1000 0,1/1000 2,1/1000 0,1/1000 0,0/1000|1,1/1000 1,1/1000 1,2/1000 2,2/1000 2,2/1000 2,1/1000|4999950000,4999950000/1000 4999950000,4999950000/1000 4999950000,100000/1000 6,100000/1000 9999900000,100000/1000 9999900000,50000/1000
// A counted let of a loop's round that a constructor written as one self-call argument stores and
// a later argument reads again: handed on bare, in a second cell, in a cell consed onto the
// accumulator, consed onto it as it is, or all at once. Each holder has a reference of its own,
// over 0, 1, 2 and 100,000 rounds, read after 1,000 further allocations.
let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

type Box =
    | Cell(List(Int))
    | Fn(Int -> Int)

type Tag =
    | Named(Str)
    | Other(Int -> Int)

let num (n: Int) = Ashes.Text.fromInt(n)

let grow (xs: List(Int)) (i: Int) = i :: xs

let recursive total (xs: List(Int)) (acc: Int) =
    match xs with
        | [] -> acc
        | x :: rest -> total(rest)(acc + x)

let recursive count xs (acc: Int) =
    match xs with
        | [] -> acc
        | _ :: rest -> count(rest)(acc + 1)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(num(n) :: acc)

let whole h =
    match h with
        | Cell(js) -> total(js)(0)
        | Fn(f) -> f(100)

let width t =
    match t with
        | Named(s) -> Ashes.Text.length(s)
        | Other(f) -> f(1)

let recursive first i n view prev =
    if i == n
    then (whole(view), total(prev)(0))
    else
        let more = grow(prev)(i)
        in first(i + 1)(n)(Cell(more))(more)

let recursive twice i n prev view other =
    if i == n
    then (whole(view), whole(other))
    else
        let more = grow(prev)(i)
        in twice(i + 1)(n)(more)(Cell(more))(Cell(more))

let recursive gather i n prev view acc =
    if i == n
    then (whole(view), count(acc)(0))
    else
        let more = grow(prev)(i)
        in gather(i + 1)(n)(more)(Cell(more))(Cell(more) :: acc)

let recursive bare i n view acc =
    if i == n
    then (width(view), count(acc)(0))
    else
        let more = num(i) + "x"
        in bare(i + 1)(n)(Named(more))(more :: acc)

let recursive every i n view prev other acc =
    if i == n
    then (whole(view) + whole(other), count(acc)(0))
    else
        let more = grow(prev)(i)
        in every(i + 1)(n)(Cell(more))(more)(Cell(more))(Cell(more) :: acc)

let recursive apart i n view prev acc =
    if i == n
    then (whole(view) + total(prev)(0), count(acc)(0))
    else
        let more = grow(prev)(i)
        in
            if i % 2 == 0
            then apart(i + 1)(n)(Cell(more))(more)(acc)
            else apart(i + 1)(n)(Cell(more))(more)(Cell(more) :: acc)

let show p =
    match p with
        | (a, b) ->
            let junk = churn(1000)([])
            in
                num(a) + "," + num(b) + "/" + num(count(junk)(0))

let run (n: Int) =
    show(first(0)(n)(Cell([]))([])) + " " + show(twice(0)(n)([])(Cell([]))(Cell([]))) + " " + show(gather(0)(n)([])(Cell([]))([])) + " " + show(bare(0)(n)(Named(""))([])) + " " + show(every(0)(n)(Cell([]))([])(Cell([]))([])) + " " + show(apart(0)(n)(Cell([]))([])([]))

Ashes.IO.print(usedThunk(Unit) + run(0) + "|" + run(1) + "|" + run(2) + "|" + run(100000))
