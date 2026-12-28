// expect: used! 90920 1000
// The declining helper is used: called once, its result printed before the rest.
// A type with a function-field constructor and a list-wrapping constructor, returned directly,
// through a forwarder and in a loop: the list cell is never released as the closure constructor.
// The values are read after 1,000 further allocations.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

type Step =
    | Act(Int -> Int)
    | Jobs(List(Str))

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
            if Ashes.Collection.List.length(names) > 6
            then
                names
                |> Ashes.Collection.List.reverse
                |> Jobs
            else
                Act(given (x) -> x + sumLen(names) * 7)

let mkJobs =
    given (v) ->
        let names = churn(5 + v)([])
        in
            names
            |> Ashes.Collection.List.reverse
            |> Jobs

let run a k =
    match a with
        | Act(f) -> f(k)
        | Jobs(js) -> k + sumLen(js)

let recursive loop i acc =
    if i == 0
    then acc
    else
        loop(i - 1)(acc + run(app(mk))(i) + run(app(mkJobs))(i) + run(mk(i))(1) + run(mkJobs(i))(1))

let a = app(mk)

let b = app(mkJobs)

let c = mk(3)

let noise = churn(1000)([])

Ashes.IO.print(usedThunk(Unit) + " " + Ashes.Text.fromInt(loop(200)(0) + run(a)(12) + run(b)(12) + run(c)(12)) + " " + Ashes.Text.fromInt(sumLen(noise)))
