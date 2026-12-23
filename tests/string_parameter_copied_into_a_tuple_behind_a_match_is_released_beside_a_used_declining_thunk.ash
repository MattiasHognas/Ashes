// expect: used! 1903723 0 9 19 20 sh3 cl45 mv52 | 1903723 0 9 19 20 sh3 cl45 mv52 1000
// A function returns its string parameter in a tuple built in a match arm. The tuple stores a copy,
// so the string the entry owns is released at the return, on every arm, also when an arm compares,
// measures or concatenates it; an arm storing it in a constructor keeps it. Loops of 0, 1, 2 and
// 100,000 iterations keep every tuple in a list, read twice after 1,000 further allocations.
// Beside a used declining thunk: the thunk is only called, never stored.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive up i acc =
    if i == 0
    then (i, acc)
    else up(i - 1)(i :: acc)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let plain (n: Int) (x: Str) =
    match up(n)([]) with
        | (_, ys) -> (x, Ashes.Collection.List.length(ys))

let armed (n: Int) (x: Str) =
    match up(n)([]) with
        | (_, y :: _) ->
            if x == "s3"
            then (x, 1)
            else (x, y + Ashes.Text.byteLength(x + "!"))
        | (_, _) -> (x, 0)

let withClosure (n: Int) (x: Str) =
    match up(n)([]) with
        | (_, ys) ->
            (x, given (k: Int) -> k + Ashes.Collection.List.length(ys))

type Kept =
    | Kept(Str, Int)

let moved (n: Int) (x: Str) =
    match up(n)([]) with
        | (_, y :: _) -> (Kept(x)(y), y)
        | (_, _) -> (Kept(x + "?")(0), 0)

let recursive keep (i: Int) acc =
    if i <= 0
    then acc
    else keep(i - 1)(plain(i % 5)("p" + Ashes.Text.fromInt(i)) :: armed(i % 3)("s" + Ashes.Text.fromInt(i)) :: acc)

let recursive total ps (acc: Int) =
    match ps with
        | [] -> acc
        | (s, n) :: rest -> total(rest)(acc + Ashes.Text.byteLength(s) + n)

let applied p =
    match p with
        | (s, f) ->
            s + Ashes.Text.fromInt(f(2))

let opened p =
    match p with
        | (Kept(s, n), m) -> s + Ashes.Text.fromInt(n + m)

let kept = keep(100000)([])

let one = plain(4)("one" + Ashes.Text.fromInt(1))

let shared = "sh" + Ashes.Text.fromInt(3)

let twice = plain(1)(shared) :: armed(2)(shared) :: []

let closed = withClosure(3)("cl" + Ashes.Text.fromInt(4))

let held = moved(2)("mv" + Ashes.Text.fromInt(5))

let noise =
    []
    |> churn(1000)
    |> Ashes.Collection.List.length

let show u =
    Ashes.Text.fromInt(total(kept)(0)) + " " + Ashes.Text.fromInt(total(keep(0)([]))(0)) + " " + Ashes.Text.fromInt(total(keep(1)([]))(0)) + " " + Ashes.Text.fromInt(total(keep(2)([]))(0)) + " " + Ashes.Text.fromInt(total(one :: twice)(0)) + " " + shared + " " + applied(closed) + " " + opened(held)

Ashes.IO.print(usedThunk(0) + " " + show(Unit) + " | " + show(Unit) + " " + Ashes.Text.fromInt(noise))
