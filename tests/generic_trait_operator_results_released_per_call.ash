// expect: 15450
type Box =
    | Box(Int)

let unpack boxed =
    match boxed with
        | Box(inner) -> inner

implement Add(Box) =
    | add =
        given (left) ->
            given (right) -> Box(unpack(left) + unpack(right))

implement Negate(Box) =
    | negate =
        given (value) -> Box(unpack(value) + 3)

let twice : a -> a requires {Add(a), Negate(a)} =
    given (value) -> -value + -(value + value)

let recursive go i acc =
    if i == 100
    then acc
    else
        go(i + 1)(acc + unpack(twice(Box(i))))

0
|> go(0)
|> Ashes.Text.fromInt
|> Ashes.IO.print
