// expect: used! 11 1111 11 11 11 1111 0 14 1400000 1000
// A top-level constrained function that is itself a counted closure at its evidence (`let clear =
// cancel(Unit)`) put into a constrained value's literal: a pair, a pair of two, a list, `Some`, a
// nested pair and a function's result. The element's closure went into the arena aggregate with a
// reference nothing released, three cells for every read. 0, 1 and 100,000 reads; read after 1,000
// further allocations. Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

type Box =
    | Box(Int)

implement BitXor(Box) =
    | bitXor =
        given (left) ->
            given (right) ->
                match (left, right) with
                    | (Box(x), Box(y)) -> Box((x ^ y) + 11)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let cancel : Unit -> a -> a requires {BitXor(a)} =
    given (_marker) ->
        given (value) -> value ^ value

let clear = cancel(Unit)

let open b =
    match b with
        | Box(n) -> Ashes.Text.fromInt(n)

let pair = (clear, 1)

let twice = (clear, clear)

let listed = [clear, clear]

let held = Some(clear)

let nested = ((clear, 1), 2)

let make (u: Int) = (clear, u)

let onPair (u: Int) =
    match pair with
        | (g, n) ->
            Box(u + n)
            |> g
            |> open

let onTwice (u: Int) =
    match twice with
        | (g, h) ->
            Box(g(u))
            |> h
            |> open

let onList (u: Int) =
    match listed with
        | f :: g :: _ ->
            open(f(Box(u))) + open(g(Box(u)))
        | _ -> "none"

let onHeld (u: Int) =
    match held with
        | Some(f) ->
            Box(u)
            |> f
            |> open
        | None -> "none"

let onNested (u: Int) =
    match nested with
        | ((f, _n), _m) ->
            Box(u)
            |> f
            |> open

let onMade (u: Int) =
    match make(u) with
        | (f, n) ->
            Box(n)
            |> f
            |> open

let recursive loop (i: Int) (acc: Int) =
    if i == 0
    then acc
    else loop(i - 1)(acc + Ashes.Text.byteLength(onPair(i) + onTwice(i) + onList(i) + onHeld(i) + onNested(i) + onMade(i)))

let once = onPair(1) + " " + onList(1) + " " + onHeld(1) + " " + onNested(1) + " " + onMade(1) + " " + onTwice(1) + onTwice(2)

let counts =
    Ashes.Text.fromInt(loop(0)(0)) + " " + Ashes.Text.fromInt(loop(1)(0)) + " " + Ashes.Text.fromInt(loop(100000)(0))

let noise = churn(1000)([])

Ashes.IO.print(usedThunk(0) + " " + once + " " + counts + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)))
