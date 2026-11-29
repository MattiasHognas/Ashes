// expect: 360305
import Ashes.Number.BigInt as big
let mk n =
    2
    |> big.fromInt
    |> big.mul(big.fromInt(n))

let asInt r =
    match r with
        | Ok(v) -> v
        | Error(e) -> -1

let recursive go i acc =
    if i == 200
    then acc
    else
        let a =
            2
            |> mk
            |> big.add(mk(i))
            |> big.toInt
            |> asInt
        in
            let b =
                1
                |> mk
                |> big.sub(mk(i))
                |> big.toInt
                |> asInt
            in
                let c =
                    mk(i) * mk(3)
                    |> big.toInt
                    |> asInt
                in
                    let d =
                        mk(i) + mk(3) - mk(1)
                        |> big.toInt
                        |> asInt
                    in
                        let e =
                            mk(i + 1) / mk(1) % mk(5)
                            |> big.toInt
                            |> asInt
                        in
                            let f =
                                if mk(i) < mk(4) || mk(i) == mk(6)
                                then 1
                                else 0
                            in go(i + 1)(acc + a + b + c + d + e + f)

0
|> go(0)
|> Ashes.Text.fromInt
|> Ashes.IO.print
