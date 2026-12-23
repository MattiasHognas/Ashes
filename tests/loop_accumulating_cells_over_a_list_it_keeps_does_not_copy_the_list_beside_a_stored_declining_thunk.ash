// expect: used! 0/0 0/0 0/0|1/2 1/2 2/3|3/4 3/4 4/5|20000/20001 20000/20001 17142/20002
// Each iteration builds one new cell over a list the loop keeps, and puts it onto its accumulator
// inside a cell of a type with a function constructor: fresh in the argument, through a call, and
// in a handed-over result kept on one branch. An arena copy of such a value would copy the whole
// shared list every iteration, memory quadratic in the loop's length (over 4 GB here), so a value
// is copied only when it alone owns its cells. A shared one is not copied: its reference goes onto
// the owners the loop hands to its caller with the accumulator, which releases them when it is done
// with the list. `same` keeps the type's function out of counted data, so the cells are arena cells.
// Beside a stored declining thunk.
let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

type R =
    | Name(Str)
    | Jobs(List(Str))
    | Two(Str, List(Str))
    | Fn(Int -> Int)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive burn n acc =
    if n == 0
    then acc
    else burn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let mk =
    given (v) ->
        let names = churn(5 + v)([])
        in
            match v % 5 with
                | 0 -> Name(Ashes.Text.fromInt(v) + "n")
                | 2 ->
                    names
                    |> Ashes.Collection.List.reverse
                    |> Jobs
                | 4 ->
                    Fn(given (x) -> x + v)
                | _ ->
                    names
                    |> Ashes.Collection.List.reverse
                    |> Two(Ashes.Text.fromInt(v) + "t")

let show a =
    match a with
        | Name(s) -> s
        | Jobs(js) -> Ashes.Text.join(",")(js)
        | Two(s, js) -> s + ":" + Ashes.Text.join(",")(js)
        | Fn(f) ->
            1
            |> f
            |> Ashes.Text.fromInt

let weight a =
    match a with
        | Name(s) -> Ashes.Text.byteLength(s)
        | Jobs(js) -> Ashes.Collection.List.length(js)
        | Two(s, js) -> Ashes.Text.byteLength(s) + Ashes.Collection.List.length(js)
        | Fn(f) -> f(0)

let app f = f(0)

let same r =
    app(given (u) -> r)

let captureInResult n =
    Fn(given (x) ->
        x + weight(mk(n)))

let viaCapture n =
    (let r = mk(n)
    in
        let f =
            given (v) -> r
        in app(f))

let showAll xs =
    xs
    |> Ashes.Collection.List.map(show)
    |> Ashes.Text.join(";")

let recursive total xs acc =
    match xs with
        | [] -> acc
        | x :: rest ->
            total(rest)(acc + Ashes.Text.byteLength(show(x)))

let keep r =
    match r with
        | Jobs(js) -> Two("kept")(js)
        | other -> other

let pick k a b =
    if k % 2 == 0
    then a
    else b

let firstOf r =
    match r with
        | Jobs(h :: _) -> h
        | _ -> "-"

let push x xs = x :: xs

let share big n =
    if n % 7 == 6
    then
        Fn(given (x) -> x + n)
    else
        big
        |> push("q")
        |> Two("s")

let recursive loopFresh i n big acc =
    if i == n
    then acc
    else
        loopFresh(i + 1)(n)(big)(Jobs(push("q")(big)) :: acc)

let recursive loopCall i n big acc =
    if i == n
    then acc
    else
        loopCall(i + 1)(n)(big)(keep(big
        |> push("q")
        |> Jobs) :: acc)

let recursive loopKept i n big acc =
    if i == n
    then acc
    else
        let x = share(big)(i)
        in
            match x with
                | Two(s, js) ->
                    let z = Jobs(s :: js)
                    in
                        if i % 2 == 0
                        then loopKept(i + 1)(n)(big)(z :: x :: acc)
                        else loopKept(i + 1)(n)(big)(acc)
                | _ -> loopKept(i + 1)(n)(big)(acc)

let sizeOf xs =
    match xs with
        | Jobs(js) :: _ -> Ashes.Collection.List.length(js)
        | Two(_, js) :: _ -> Ashes.Collection.List.length(js)
        | _ -> 0

let report xs =
    Ashes.Text.fromInt(Ashes.Collection.List.length(xs)) + "/" + Ashes.Text.fromInt(sizeOf(xs))

let run n =
    (let big = churn(n)([])
    in
        report(loopFresh(0)(n)(big)([])) + " " + report(loopCall(0)(n)(big)([])) + " " + report(loopKept(0)(n)(big)([])))

Ashes.IO.print(usedThunk(Unit) + " " + run(0) + "|" + run(1) + "|" + run(3) + "|" + run(20000))
