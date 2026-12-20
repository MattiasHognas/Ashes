// expect: 7
let thunk f x =
    given (_u) -> f(x)

let recursive carried (n: Int) (f: Int -> Int) =
    if n == 0
    then f(1)
    else
        carried(n - 1)(given (x) -> f(x) + n)

(given (x) -> x)
|> carried(3)
|> Ashes.Text.fromInt
|> Ashes.IO.print
