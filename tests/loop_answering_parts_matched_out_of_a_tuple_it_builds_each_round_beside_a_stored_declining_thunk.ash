// expect: used! 262 261 272 275 262 262 262 | 265 261 305 302 265 265 265 | 262 261 272 275 262 262 265 | 265 261 305 302 265 265 305
// A loop builds a tuple of a new closure and one of its closure parameters on every round and takes
// it apart: the exit answers a tuple of its parts in order, twice the same part, a part beside a
// parameter, or the tuple itself; the other rounds hand a parameter, a part, or a closure over a
// part on. 0, 1, 2 and 41 rounds, with allocations between the answer and its use.
// Beside a declining thunk that data keeps.
let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)("b" + Ashes.Text.fromInt(i) :: acc)

let mk (n: Int) =
    (let xs = build(n)([])
    in
        given (x: Int) -> x + Ashes.Collection.List.length(xs))

let recursive answersBoth (n: Int) (sum: Int) (a: Int -> Int) (b: Int -> Int) =
    (let t =
        let c = mk(n % 4)
        in (c, b)
    in
        match t with
            | (f, g) ->
                if n <= 0
                then (f, g)
                else answersBoth(n - 1)(sum + f(1) + g(sum % 3))(b)(a))

let recursive answersFirstTwice (n: Int) (sum: Int) (a: Int -> Int) (b: Int -> Int) =
    (let t =
        let c = mk(n % 4)
        in (c, b)
    in
        match t with
            | (f, g) ->
                if n <= 0
                then (f, f)
                else answersFirstTwice(n - 1)(sum + f(1) + g(sum % 3))(b)(a))

let recursive answersSecondTwice (n: Int) (sum: Int) (a: Int -> Int) (b: Int -> Int) =
    (let t =
        let c = mk(n % 4)
        in (c, b)
    in
        match t with
            | (f, g) ->
                if n <= 0
                then (g, g)
                else answersSecondTwice(n - 1)(sum + f(1) + g(sum % 3))(b)(a))

let recursive answersPartAndParameter (n: Int) (sum: Int) (a: Int -> Int) (b: Int -> Int) =
    (let t =
        let c = mk(n % 4)
        in (c, b)
    in
        match t with
            | (f, g) ->
                if n <= 0
                then (g, a)
                else answersPartAndParameter(n - 1)(sum + f(1) + g(sum % 3))(b)(a))

let recursive answersWhole (n: Int) (sum: Int) (a: Int -> Int) (b: Int -> Int) =
    (let t =
        let c = mk(n % 4)
        in (c, b)
    in
        match t with
            | (f, g) ->
                if n <= 0
                then t
                else answersWhole(n - 1)(sum + f(1) + g(sum % 3))(b)(a))

let recursive handsPartOn (n: Int) (sum: Int) (a: Int -> Int) (b: Int -> Int) =
    (let t =
        let c = mk(n % 4)
        in (c, b)
    in
        match t with
            | (f, g) ->
                if n <= 0
                then (f, g)
                else handsPartOn(n - 1)(sum + f(1) + g(sum % 3))(g)(a))

let recursive handsClosureOverPartOn (n: Int) (sum: Int) (a: Int -> Int) (b: Int -> Int) =
    (let t =
        let c = mk(n % 4)
        in (c, b)
    in
        match t with
            | (f, g) ->
                if n <= 0
                then (f, g)
                else
                    handsClosureOverPartOn(n - 1)(sum + f(1) + g(sum % 3))(given (x: Int) -> g(x) + f(x) % 5)(a))

let sum p =
    match p with
        | (f, g) -> f(1) * 10 + g(1)

let shared = mk(4)

let recursive burn (n: Int) (acc: Int) =
    if n <= 0
    then acc
    else
        burn(n - 1)((acc + Ashes.Collection.List.length(build(5)([]))) % 1000)

let used p =
    (let z = burn(50)(0)
    in Ashes.Text.fromInt(sum(p) + z))

let one (n: Int) =
    Ashes.Text.join(" ")([1
    |> mk
    |> answersBoth(n)(0)(shared)
    |> used, 1
    |> mk
    |> answersFirstTwice(n)(0)(shared)
    |> used, 1
    |> mk
    |> answersSecondTwice(n)(0)(shared)
    |> used, 1
    |> mk
    |> answersPartAndParameter(n)(0)(shared)
    |> used, 1
    |> mk
    |> answersWhole(n)(0)(shared)
    |> used, 1
    |> mk
    |> handsPartOn(n)(0)(shared)
    |> used, 1
    |> mk
    |> handsClosureOverPartOn(n)(0)(shared)
    |> used])

Ashes.IO.print(usedThunk(0) + " " + one(0) + " | " + one(1) + " | " + one(2) + " | " + one(41))
