// expect: 6 6 -1 265252859812191058636308480000000
// A fresh big integer a call returns is released once a builtin that keeps no reference to it
// reads it: a conversion to a string or an integer, or a comparison.
import Ashes.Number.BigInt as big
let mk n =
    2
    |> big.fromInt
    |> big.mul(big.fromInt(n))

let recursive fact n acc =
    if n == 0
    then acc
    else
        n
        |> big.fromInt
        |> big.mul(acc)
        |> fact(n - 1)

let asInt r =
    match r with
        | Ok(v) -> v
        | Error(e) -> -1

Ashes.IO.print(Ashes.Text.fromBigInt(mk(3)) + " " + Ashes.Text.fromInt(3
|> mk
|> big.toInt
|> asInt) + " " + Ashes.Text.fromInt(2
|> mk
|> big.compare(mk(1))) + " " + Ashes.Text.fromBigInt(1
|> big.fromInt
|> fact(30)))
