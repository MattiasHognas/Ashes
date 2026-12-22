// expect: used! 112845 1000
// The declining helper is used: called once, its result printed before the rest.
// A type with a function constructor first and an Int, a string, a list and a nullary constructor
// after it, made through forwarders, directly and in a loop: a kept cell is released as the
// constructor its tag names, never as the first one. The values are read after 1,000 further
// allocations.
type Step =
    | Act(Int -> Int)
    | Num(Int)
    | Name(Str)
    | Jobs(List(Str))
    | Nil

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive sumLen xs =
    match xs with
        | [] -> 0
        | _ :: r -> 1 + sumLen(r)

let app f = f(0)

let app2 f = app(f)

let mk =
    given (v) ->
        let names = churn(5 + v)([])
        in
            match v % 5 with
                | 0 ->
                    Act(given (x) -> x + sumLen(names) * 7)
                | 1 -> Num(sumLen(names) + v)
                | 2 ->
                    Name(Ashes.Text.fromInt(sumLen(names)) + "n")
                | 3 -> Jobs(names)
                | _ -> Nil

let run a k =
    match a with
        | Act(f) -> f(k)
        | Num(n) -> n + k
        | Name(s) -> Ashes.Text.byteLength(s) + k
        | Jobs(js) -> sumLen(js) + k
        | Nil -> k

let recursive loop i acc =
    if i == 0
    then acc
    else
        loop(i - 1)(acc + run(app(mk))(i) + run(app2(given (v) -> mk(i)))(1) + run(mk(i))(2))

let a =
    app2(given (v) -> mk(1))

let b =
    app2(given (v) -> mk(2))

let c =
    app2(given (v) -> mk(3))

let d =
    app2(given (v) -> mk(4))

let noise = churn(1000)([])

Ashes.IO.print(usedThunk(Unit) + " " + Ashes.Text.fromInt(loop(200)(0) + run(a)(12) + run(b)(12) + run(c)(12) + run(d)(12)) + " " + Ashes.Text.fromInt(sumLen(noise)))
