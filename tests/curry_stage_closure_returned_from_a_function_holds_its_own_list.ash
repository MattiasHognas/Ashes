// expect: 1477
// A function returning a partial application of a list it made (`sumList(makeList(n))`, also with
// the list let-bound first) returns the stage's closure. The closure is copied onto the
// reference-counted heap with a reference of its own to the list, so the function releases its own
// reference and the caller releases the closure once it has applied it.

let recursive makeList (count: Int) =
    if count == 0
    then []
    else 7 :: makeList(count - 1)

let recursive sumList (values: List(Int)) (total: Int) =
    match values with
        | [] -> total
        | value :: rest -> sumList(rest)(total + value)

let summer (count: Int) =
    count
    |> makeList
    |> sumList

let letSummer (count: Int) =
    (let values = makeList(count)
    in sumList(values))

let bound =
    (let g = summer(100)
    in g(0))

let twice = summer(10)(0) + summer(1)(0)

let fromLet = letSummer(100)(0)

bound + twice + fromLet
|> Ashes.Text.fromInt
|> Ashes.IO.print
