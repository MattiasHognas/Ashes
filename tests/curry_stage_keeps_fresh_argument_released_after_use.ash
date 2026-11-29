// expect: 1400
// A partial application of a fresh list (`sumList(makeList(200))`) is a closure whose arena
// environment holds the list. The caller keeps its own reference to the list, which waits in an
// owned slot until the function's result is settled, so the list is released once the closure has
// been applied, also when the closure is returned from a function and applied by its caller.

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

let applied =
    100
    |> makeList
    |> sumList
    |> (given (f) -> f(0))

let returned = summer(100)(0)

applied + returned
|> Ashes.Text.fromInt
|> Ashes.IO.print
