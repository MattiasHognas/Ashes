// expect: 30
import Ashes.Number.BigInt as big
let digits n = Ashes.Text.fromInt(n) + "0"

let recursive go i acc =
    if i == 3
    then acc
    else
        let parsed =
            i
            |> digits
            |> Ashes.Text.parseBigInt
        in
            match parsed with
                | Ok(b) ->
                    match big.toInt(b) with
                        | Ok(v) -> go(i + 1)(acc + v)
                        | Error(_) -> go(i + 1)(acc)
                | Error(_) -> go(i + 1)(acc)

0
|> go(0)
|> Ashes.Text.fromInt
|> Ashes.IO.print
