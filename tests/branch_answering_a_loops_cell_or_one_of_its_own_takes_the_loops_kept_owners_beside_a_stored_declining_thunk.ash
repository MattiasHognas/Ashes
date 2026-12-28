// expect: used!7,0,4;8,3,101;4,1,1;64,36,28;83,28,28
// Beside a stored declining thunk a function answers, on one branch, with the arena cell a loop
// returns and asks for the owners behind it in a cell of its own. Its caller's request was joined to
// the same word: two addresses made one that is no cell's, the loop answered nobody and its lists
// stayed. Covered: a loop's result against a cell written there, against the same loop's for
// another count, two branches deep, through a second function.
let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

type H =
    | Cell(List(Int))
    | Both(List(Int), H)
    | Fn(Int -> Int)

let num (n: Int) = Ashes.Text.fromInt(n)

let grow (xs: List(Int)) (i: Int) = i :: xs

let recursive total (xs: List(Int)) (acc: Int) =
    match xs with
        | [] -> acc
        | x :: rest -> total(rest)(acc + x)

let recursive whole h =
    match h with
        | Cell(js) -> total(js)(0)
        | Both(js, r) -> total(js)(0) * 2 + whole(r)
        | Fn(f) -> f(100)

let recursive viewOnly i n prev old view =
    if i == n
    then view
    else
        let more = grow(prev)(i)
        in
            viewOnly(i + 1)(n)(more)(prev)(if i % 3 == 0
            then Cell(old)
            else Cell(more))

let mid (n: Int) = viewOnly(0)(n)([])([])(Cell([]))

let own (n: Int) =
    if n == 1
    then Cell([7])
    else mid(n)

let same (n: Int) =
    if n == 1
    then mid(3)
    else mid(n)

let deep (n: Int) =
    if n == 0
    then Cell([4])
    else
        match n % 2 with
            | 0 -> own(n)
            | _ ->
                if n > 5
                then mid(n + 1)
                else
                    Fn(given (k: Int) -> k + n)

let once (n: Int) =
    num(whole(own(n)) + whole(own(n + 1))) + "," + num(n
    |> same
    |> whole) + "," + num(n
    |> deep
    |> whole)

Ashes.IO.print(usedThunk(Unit) + once(0) + ";" + once(1) + ";" + once(2) + ";" + once(9) + ";" + once(10))
