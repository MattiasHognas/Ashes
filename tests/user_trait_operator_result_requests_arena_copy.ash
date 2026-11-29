// expect: 9|-1|-5
type Box =
    | Box(Int)

let value boxed =
    match boxed with
        | Box(inner) -> inner

implement Add(Box) =
    | add =
        given (left) ->
            given (right) -> Box(value(left) + value(right))

implement Subtract(Box) =
    | subtract =
        given (left) ->
            given (right) -> Box(value(left) - value(right))

implement Negate(Box) =
    | negate =
        given (boxed) -> Box(-value(boxed))

let showBox boxed =
    boxed
    |> value
    |> Ashes.Text.fromInt

Ashes.IO.print(showBox(Box(7) + Box(2)) + "|" + showBox(Box(7) - Box(8)) + "|" + showBox(-Box(5)))
