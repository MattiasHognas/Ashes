// expect: used! 1,2,3,4,5 3t:1,2,3,4,5,6 3t:1,2,3,4,5,6 5t:1,2,3,4,5,6,7,8 7t:1,2,3 1,2,3,4,5 1,2,3,4,5,6,7 | 1,2,3,4,5 3t:1,2,3,4,5,6 3t:1,2,3,4,5,6 5t:1,2,3,4,5,6,7,8 7t:1,2,3 1,2,3,4,5 1,2,3,4,5,6,7 | 0 28 64 4333365 | 1000
// A function builds two or three owned values and returns one of them, picked by a match, by a
// closure over the pair, by a test, or twice the same. The caller takes over the one returned, and
// the others are released. Each result is read twice after 1,000 further allocations, and a loop
// of 0, 1, 2 and 100,000 iterations picks three times each.
// Beside a used declining thunk: the thunk is only called, never stored.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

type R =
    | Jobs(List(Str))
    | Two(Str, List(Str))
    | Fn(Int -> Int)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let mk v =
    (let names = churn(3 + v % 7)([])
    in
        if v % 2 == 0
        then Jobs(names)
        else Two(Ashes.Text.fromInt(v) + "t")(names))

let show a =
    match a with
        | Jobs(js) -> Ashes.Text.join(",")(js)
        | Two(s, js) -> s + ":" + Ashes.Text.join(",")(js)
        | Fn(f) ->
            1
            |> f
            |> Ashes.Text.fromInt

let app f = f(0)

let picked n =
    (let pair = (mk(n), mk(n + 1))
    in
        match pair with
            | (a, _) -> a)

let pickedByClosure n =
    (let pair = (mk(n), mk(n + 1))
    in
        app(given (v) ->
            match pair with
                | (_, b) -> b))

let pickedByTest n =
    (let a = mk(n)
    in
        let b = mk(n + 1)
        in
            let c = mk(n + 2)
            in
                if n % 3 == 0
                then a
                else
                    if n % 3 == 1
                    then b
                    else c)

let sameTwice n =
    (let a = mk(n)
    in
        let pair = (a, a)
        in
            match pair with
                | (x, y) ->
                    if n > 50
                    then x
                    else y)

let same r =
    app(given (u) -> r)

let recursive loop i acc =
    if i <= 0
    then acc
    else
        loop(i - 1)(acc + Ashes.Text.byteLength(show(picked(i)) + show(pickedByClosure(i)) + show(pickedByTest(i))))

let kept =
    [picked(2), pickedByClosure(2), pickedByTest(3), pickedByTest(4), pickedByTest(5), sameTwice(2), 4
    |> picked
    |> same]

let counts =
    [0, 1, 2, 100000]
    |> Ashes.Collection.List.map(given (n) ->
        0
        |> loop(n)
        |> Ashes.Text.fromInt)
    |> Ashes.Text.join(" ")

let spare =
    []
    |> churn(1000)
    |> Ashes.Collection.List.length

let showKept u =
    kept
    |> Ashes.Collection.List.map(show)
    |> Ashes.Text.join(" ")

Ashes.IO.print(usedThunk(0) + " " + showKept(Unit) + " | " + showKept(Unit) + " | " + counts + " | " + Ashes.Text.fromInt(spare))
