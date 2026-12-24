// expect: hzp0qk/hzp0qt#kp1qp1qp9qp1qp1qp9qp1q/p1qp1qp9qp1qp1qp9qp1qsp9qp1qp2q#kp2qp2qp9qp1qp1qp1qp9qp1qp1qp9qp1q/p1qp1qp9qp1qp1qp9qp1qsp9qp1qp2q#kp5qp5qp9qp4qp4qp4qp9qp3qp3qp3qp9qp2qp2qp2qp9qp1qp1qp1qp9qp1qp1qp9qp1q/p1qp1qp9qp1qp1qp9qp1qsp9qp1qp2q
type Hold =
    | Hold(Str, Int -> Str)

let tx i = "p" + Ashes.Text.fromInt(i) + "q"

let both h =
    match h with
        | Hold(s, f) -> s + f(9)

let recursive go (i: Int) (sum: Str) (st: Hold) (k: Int -> Str) =
    if i == 0
    then sum + both(st) + k(1)
    else
        let t = tx(i)
        in
            let r =
                Hold(t)(given (j: Int) -> t + tx(j))
            in
                let q =
                    if i % 3 == 0
                    then st
                    else r
                in
                    go(i - 1)(sum + k(i))(q)(given (j: Int) -> both(r) + tx(j))

let recursive three (i: Int) (st: Hold) (k: Int -> Str) =
    if i == 0
    then both(st) + k(2)
    else
        let t = tx(i)
        in
            let r =
                Hold(t)(given (j: Int) -> t + tx(j))
            in
                let s =
                    Hold(t + "s")(given (j: Int) -> tx(j) + t)
                in
                    let q =
                        if i % 3 == 0
                        then st
                        else
                            if i % 3 == 1
                            then r
                            else s
                    in
                        three(i - 1)(q)(given (j: Int) -> both(r) + both(s) + tx(j))

let from n =
    Hold("h")(given (j: Int) -> "z" + tx(n))

let start n =
    go(n)("")(from(n))(given (j: Int) -> "k") + "/" + three(n)(from(n))(given (j: Int) -> "t")

Ashes.IO.print(start(0) + "#" + start(1) + "#" + start(2) + "#" + start(5))
