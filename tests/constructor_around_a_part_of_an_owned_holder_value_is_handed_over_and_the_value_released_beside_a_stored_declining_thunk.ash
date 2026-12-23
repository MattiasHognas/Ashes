// expect: used! 7533344 0 112 325 485 281 | 7533344 0 112 325 485 281 1000
// A function matches an owned value and returns a new constructor around a list and a string taken
// out of it. One constructor of the type holds a function and a generic closure in the program
// declines it, so the result is an arena cell: it is handed over as a counted copy holding its own
// references, and the owned value is released. A part with a new cell in front, an empty one, the
// value itself and one part in several results stay valid. Loops of 0, 1, 2 and 100,000 iterations
// keep every result in a list, read twice after 1,000 further allocations.
type R =
    | Name(Str)
    | Jobs(List(Str))
    | Two(Str, List(Str))
    | Fn(Int -> Int)

let thunk f x =
    given (_u) -> f(x)

// The thunk's closures are kept in a list that is read later: its label is held by data, so it
// declines every function type it may be.
let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let mk (v: Int) =
    match v % 5 with
        | 0 -> Name(Ashes.Text.fromInt(v) + "n")
        | 1 -> Jobs([])
        | 2 ->
            []
            |> churn(v)
            |> Jobs
        | 3 ->
            Fn(given (x) -> x + v)
        | _ ->
            []
            |> churn(v)
            |> Two(Ashes.Text.fromInt(v) + "t")

let app f = f(0)

let same r =
    app(given (u) -> r)

let measure a =
    match a with
        | Name(s) -> Ashes.Text.byteLength(s)
        | Jobs(js) ->
            10 + Ashes.Text.byteLength(Ashes.Text.join(",")(js))
        | Two(s, js) -> 100 + Ashes.Text.byteLength(s + ":" + Ashes.Text.join(",")(js))
        | Fn(f) -> f(1)

let partOfOne (n: Int) =
    (let b = mk(n)
    in
        let size =
            n + 2
            |> mk
            |> measure
        in
            match b with
                | Jobs(js) ->
                    Two(Ashes.Text.fromInt(size))(js)
                | Two(s, js) -> Jobs(js)
                | other -> other)

let partsOfTwo (n: Int) =
    (let pair = (mk(n), mk(n + 2))
    in
        match pair with
            | (Jobs(js), Two(s, _)) -> Two(s)(js)
            | (Jobs(js), _) -> Jobs(js)
            | (_, b) -> b)

let consed (n: Int) =
    (let b = mk(n)
    in
        match b with
            | Jobs(js) -> Jobs("new" :: js)
            | Two(s, js) -> Two(s)(s :: js)
            | other -> other)

let twice (n: Int) =
    (let b = mk(n)
    in
        match b with
            | Two(s, js) -> [Two(s)(js), Jobs(js), Name(s)]
            | other -> [other])

let recursive keep (i: Int) acc =
    if i <= 0
    then acc
    else keep(i - 1)(partOfOne(i % 7) :: partsOfTwo(i % 6) :: acc)

let recursive total rs (acc: Int) =
    match rs with
        | [] -> acc
        | r :: rest -> total(rest)(acc + measure(r))

let kept = keep(100000)([])

let few = [partOfOne(2), partOfOne(4), partOfOne(1), partsOfTwo(2), partsOfTwo(1), consed(2), consed(4), consed(1)]

let shared =
    4
    |> twice
    |> Ashes.Collection.List.append(twice(9))

let applied = same(3)

let noise =
    []
    |> churn(1000)
    |> Ashes.Collection.List.length

let show u =
    Ashes.Text.fromInt(total(kept)(0)) + " " + Ashes.Text.fromInt(total(keep(0)([]))(0)) + " " + Ashes.Text.fromInt(total(keep(1)([]))(0)) + " " + Ashes.Text.fromInt(total(keep(2)([]))(0)) + " " + Ashes.Text.fromInt(total(few)(0)) + " " + Ashes.Text.fromInt(total(shared)(applied))

Ashes.IO.print(usedThunk(0) + " " + show(Unit) + " | " + show(Unit) + " " + Ashes.Text.fromInt(noise))
