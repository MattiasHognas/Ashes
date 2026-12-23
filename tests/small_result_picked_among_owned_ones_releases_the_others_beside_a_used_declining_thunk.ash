// expect: used! n0 3 n0/n4/3/n0 3/4,3,2,1/3t:6,5,4,3,2,1/3 32696 n0 1000
// A function builds two or three values and returns one of them: a list it owns, or a small value
// left in the arena (a string or a function in a constructor) that is none of the owned ones. The
// calls that built them were given integers only, so the one returned holds nothing of the others,
// which are released. A loop picks 1,000 times.
// Beside a used declining thunk: the thunk is only called, never stored.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

type R =
    | Name(Str)
    | Jobs(List(Str))
    | Two(Str, List(Str))
    | Fn(Int -> Int)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let mk =
    given (v) ->
        let names = churn(3 + v % 4)([])
        in
            match v % 4 with
                | 0 -> Name("n" + Ashes.Text.fromInt(v))
                | 1 ->
                    names
                    |> Ashes.Collection.List.reverse
                    |> Jobs
                | 2 ->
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

let app f = f(0)

// A closure over a value of any type: beside it the results stay outside counted closures.
let same r =
    app(given (u) -> r)

let picked n =
    (let pair = (mk(n), mk(n + 1))
    in
        match pair with
            | (a, _) -> a)

let pickedLast n =
    (let a = mk(n)
    in
        let b = mk(n + 1)
        in
            if n < 0
            then a
            else b)

let pickedOfThree n =
    (let t = (mk(n), mk(n + 1), mk(n + 2))
    in
        match t with
            | (a, b, c) ->
                if n % 3 == 0
                then a
                else
                    if n % 3 == 1
                    then b
                    else c)

let bound u =
    (let a = pickedOfThree(u)
    in
        let b = picked(u + 4)
        in
            let c = pickedLast(u + 1)
            in show(a) + "/" + show(b) + "/" + show(c) + "/" + show(a))

let name = pickedOfThree(0)

let function = picked(2)

let recursive spin i acc =
    if i <= 0
    then acc
    else
        spin(i - 1)(acc + Ashes.Text.byteLength(bound(i)))

let spare =
    []
    |> churn(1000)
    |> Ashes.Collection.List.length

Ashes.IO.print(usedThunk(0) + " " + show(same(name)) + " " + show(function) + " " + bound(0) + " " + bound(1) + " " + Ashes.Text.fromInt(spin(1000)(0)) + " " + show(name) + " " + Ashes.Text.fromInt(spare))
