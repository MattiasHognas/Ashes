// expect: used! 1000 11 11 1000
// A trait-constrained function's evidence-applied closure, passed to a generic apply and applied
// to a constructor: the trait method returns its result on the counted heap and the generic stage
// hands it back as it is, so the caller asks for the arena copy and nothing is left behind. In a
// loop, nested, and read after further allocations. Beside a used declining thunk.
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

let cancel : Unit -> a -> a requires {BitXor(a)} =
    given (_marker) ->
        given (value) -> value ^ value

let clear = cancel(Unit)

let apply f x = f(x)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let recursive loop i acc =
    if i == 0
    then acc
    else loop(i - 1)(apply(clear)(Box(i)) :: acc)

let kept = loop(1000)([])

let nested =
    Box(5)
    |> apply(clear)
    |> apply(clear)

let noise = churn(1000)([])

let first =
    match kept with
        | Box(v) :: _ -> v
        | [] -> -1

match nested with
    | Box(n) ->
        Ashes.IO.print(usedThunk(Unit) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(kept)) + " " + Ashes.Text.fromInt(first) + " " + Ashes.Text.fromInt(n) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)))
