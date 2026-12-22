// expect: used! 74719 1000
// The declining helper is used: called once, its result printed before the rest.
// A generic wrapper type whose first constructor's part is a function at one use and a string at
// another, beside a list constructor: a kept list cell is released as the list constructor at both
// uses. The values are read after 1,000 further allocations.
type R(e) =
    | Fail(e)
    | Jobs(List(Str))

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

let mkF =
    given (v) ->
        let names = churn(5 + v)([])
        in
            if v % 2 == 0
            then
                names
                |> Ashes.Collection.List.reverse
                |> Jobs
            else
                Fail(given (x) -> x + sumLen(names))

let mkS =
    given (v) ->
        let names = churn(5 + v)([])
        in
            if v % 2 == 0
            then
                names
                |> Ashes.Collection.List.reverse
                |> Jobs
            else
                Fail(Ashes.Text.fromInt(sumLen(names)) + "s")

let runF a k =
    match a with
        | Fail(f) -> f(k)
        | Jobs(js) -> sumLen(js) + k

let runS a k =
    match a with
        | Fail(s) -> Ashes.Text.byteLength(s) + k
        | Jobs(js) -> sumLen(js) + k

let recursive loop i acc =
    if i == 0
    then acc
    else
        loop(i - 1)(acc + runF(app(mkF))(i) + runS(app(mkS))(i) + runF(mkF(i))(1) + runS(mkS(i))(1))

let a = app(mkF)

let b = app2(mkS)

let c = mkF(3)

let d = mkS(3)

let noise = churn(1000)([])

Ashes.IO.print(usedThunk(Unit) + " " + Ashes.Text.fromInt(loop(200)(0) + runF(a)(12) + runS(b)(12) + runF(c)(12) + runS(d)(12)) + " " + Ashes.Text.fromInt(sumLen(noise)))
