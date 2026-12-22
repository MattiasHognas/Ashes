// expect: used! 27177 1000
// The declining helper is used: called once, its result printed before the rest.
// A function returns a cell of a type with a function field that it built on the
// reference-counted heap, and its callers reach it through a forwarder (`app f = f(0)`), directly,
// through a second forwarder and in a loop: asked for the whole result, the function says it
// handed the cell over and the caller releases it. An arm returning a shared cell hands nothing
// over. The cells are applied after 1,000 further allocations.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

type Action =
    | Action(Int -> Int)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive sumLen xs =
    match xs with
        | [] -> 0
        | _ :: r -> 1 + sumLen(r)

let app f = f(0)

let mk =
    given (v) ->
        let names = churn(5 + v)([])
        in
            Action(given (x) -> x + sumLen(names) * 7)

let run a k =
    match a with
        | Action(f) -> f(k)

let app2 f = app(f)

let shared =
    Action(given (x) -> x + 1)

let pick =
    given (v) ->
        if v == 0
        then shared
        else
            Action(given (x) ->
                x + sumLen(churn(3)([])))

let recursive loop i acc =
    if i == 0
    then acc
    else
        match app(mk) with
            | Action(g) -> loop(i - 1)(acc + g(i))

let a = app(mk)

let b = app2(pick)

let c =
    app2(given (v) -> pick(1))

let noise = churn(1000)([])

Ashes.IO.print(Ashes.Text.fromInt(loop(200)(0) + run(a)(12) + run(b)(12) + run(c)(12) + run(shared)(1)) + " " + Ashes.Text.fromInt(sumLen(noise)))
