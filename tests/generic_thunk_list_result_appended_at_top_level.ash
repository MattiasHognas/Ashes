// expect: 1,2,5,6,7
// A generic forwarder's closure result, read at top level after the call's arena region is reclaimed.
import Ashes.Collection.List.append
let thunk f x =
    given (_u) -> f(x)

let listThunk =
    thunk(given (n: Int) -> [n, n + 1, n + 2])(5)

let shown =
    0
    |> listThunk
    |> append([1, 2])

shown
|> Ashes.Collection.List.map(given (n: Int) -> Ashes.Text.fromInt(n))
|> Ashes.Text.join(",")
|> Ashes.IO.print
