// expect: used! 27-long-enough-to-be-counted/7-long-enough-to-be-counted/27-long-enough-to-be-counted 21item22item23item24item25item 28held328held4 2yz 29thr 21-long-enough-to-be-counted/1-long-enough-to-be-counted/21-long-enough-to-be-counted 2893
// A tuple of strings handed over to its caller, whose argument is used again after the call, which is
// called twice with one string or with a view of another, kept in a list or by a closure, and passed
// through a function: each string is released once, after its last use, over 20,000 rounds. Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive lengths xs =
    match xs with
        | [] -> 0
        | x :: rest -> Ashes.Text.byteLength(x) + lengths(rest)

let run x =
    match Some(1) with
        | Some(k) -> (k, x)
        | None -> (0, x)

let twice x =
    x
    |> run
    |> run

let text p =
    match p with
        | (a, (b, c)) -> Ashes.Text.fromInt(a + b) + c

let again v =
    (let s = Ashes.Text.fromInt(v) + "-long-enough-to-be-counted"
    in
        let p = twice(s)
        in
            let q = twice(s)
            in text(p) + "/" + s + "/" + text(q))

let recursive collect n acc =
    if n == 0
    then acc
    else collect(n - 1)(twice(Ashes.Text.fromInt(n) + "item") :: acc)

let recursive texts ps acc =
    match ps with
        | [] -> acc
        | p :: rest -> texts(rest)(acc + text(p))

let holder v =
    (let p = twice(Ashes.Text.fromInt(v) + "held")
    in
        given (u) -> text(p) + Ashes.Text.fromInt(u))

let viewed (s: Str) =
    match Ashes.Text.uncons(s) with
        | None -> "empty"
        | Some((_, rest)) ->
            rest
            |> twice
            |> text

let passed p = p

let through v =
    Ashes.Text.fromInt(v) + "thr"
    |> twice
    |> passed
    |> text

let recursive rounds n last =
    if n == 0
    then last
    else
        n
        |> again
        |> viewed
        |> rounds(n - 1)

let kept = collect(5)([])

let held = holder(8)

let noise = churn(1000)([])

Ashes.IO.print(usedThunk(0) + " " + again(7) + " " + texts(kept)("") + " " + held(3) + held(4) + " " + viewed("xyz") + " " + through(9) + " " + rounds(20000)("") + " " + Ashes.Text.fromInt(lengths(noise)))
