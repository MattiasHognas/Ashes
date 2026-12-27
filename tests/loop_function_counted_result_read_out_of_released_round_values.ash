// expect: 4s4:
import Ashes.IO
let show (v: (Int, Str, List(Str))) =
    match v with
        | (k, s, js) -> Ashes.Text.fromInt(k) + s + ":" + Ashes.Text.join(",")(js)

let recursive churn k n acc =
    match n with
        | 0 -> acc
        | _ -> churn(k)(n - 1)("c" + Ashes.Text.fromInt(k + n) :: acc)

let ls i = ["a", "b"]

let mk i = (i, "s" + Ashes.Text.fromInt(i), ls(i))

let recursive qselC i n st =
    if i == n
    then st
    else
        let q =
            match mk(i) with
                | (k, s, _) -> (k, s, [])
        in
            let recursive inner j a =
                if j == 2
                then
                    if i % 2 == 0
                    then q
                    else a
                else inner(j + 1)(a)
            in
                st
                |> inner(0)
                |> qselC(i + 1)(n)

1
|> mk
|> qselC(0)(6)
|> show
|> Ashes.IO.print
