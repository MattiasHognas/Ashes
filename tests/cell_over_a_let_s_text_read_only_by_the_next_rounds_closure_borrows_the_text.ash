// expect: hzk#khzp1qp1qp9qp1q#kp3qp3qp9qp2qp2qp2qp9qp1qhzp1qp1qp9qp1q#kkp1qp1qp9q#p6qp6qp9qp3qp6qp6qp9qp3qkp7qp7qp9qp0q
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
                go(i - 1)(sum + k(i))(st)(given (j: Int) -> both(r) + tx(j))

let inside n =
    (let recursive walk (i: Int) (sum: Str) (ks: List(Int -> Str)) (k: Int -> Str) =
        if i == n
        then
            sum + Ashes.Text.join("+")(Ashes.Collection.List.map(given (f: Int -> Str) -> f(5))(ks)) + k(0)
        else
            let t = tx(i + n)
            in
                let r =
                    Hold(t)(given (j: Int) -> t + tx(j))
                in
                    match k(i) with
                        | "k" ->
                            walk(i + 1)(sum + k(i))(k :: ks)(given (j: Int) -> both(r))
                        | other ->
                            walk(i + 1)(other + k(i))(ks)(given (j: Int) -> both(r) + tx(j))
    in
        walk(0)("")([])(given (j: Int) -> "k"))

let start n =
    go(n)("")(Hold("h")(given (j: Int) -> "z"))(given (j: Int) -> "k")

Ashes.IO.print(start(0) + "#" + start(1) + "#" + start(3) + "#" + inside(1) + "#" + inside(4))
