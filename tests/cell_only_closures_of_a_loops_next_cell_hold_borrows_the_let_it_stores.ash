// expect: hzk/skp1qp1qnp1qp1qp1qp1qp1qp1q#kp1qp1qnp1qp1qp1qp1qp1qp1q/skp2qp2qp2qp1qp1qp1qnp1qp1qp1qp1qp1qp1q#kp2qp2qp2qp1qp1qp1qnp1qp1qp1qp1qp1qp1q/skp3qp3qp3qp2qp2qp2qp2qp1qp1qp1qnp1qp1qp1qp1qp1qp1q#kp5qp5qp5qp4qp4qp4qp4qp3qp3qp3qp3qp2qp2qp2qp2qp1qp1qp1qnp1qp1qp1qp1qp1qp1q/skp6qp6qp6qp5qp5qp5qp5qp4qp4qp4qp4qp3qp3qp3qp3qp2qp2qp2qp2qp1qp1qp1qnp1qp1qp1qp1qp1qp1q
type Hold =
    | Hold(Str, Int -> Str)

let tx i = "p" + Ashes.Text.fromInt(i) + "q"

let recursive two (i: Int) (sum: Str) (st: Hold) (k: Int -> Str) =
    if i == 0
    then
        match st with
            | Hold(s, f) -> sum + s + f(1) + k(1)
    else
        let t = tx(i)
        in
            let r =
                Hold(t)(given (j: Int) -> t + tx(j))
            in
                let q =
                    Hold(t + "n")(given (j: Int) ->
                        match r with
                            | Hold(s, f) -> f(j) + s)
                in
                    two(i - 1)(sum + k(i) + t)(q)(given (j: Int) ->
                        match r with
                            | Hold(s, f) -> s + f(j))

let from n =
    Hold("h")(given (j: Int) -> "z" + tx(n))

let start n =
    two(n)("")(Hold("h")(given (j: Int) -> "z"))(given (j: Int) -> "k") + "/" + two(n + 1)("s")(from(n))(given (j: Int) -> "k")

Ashes.IO.print(start(0) + "#" + start(1) + "#" + start(2) + "#" + start(5))
