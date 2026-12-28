// expect: none|none|none|none|none|none|nonenone|nonenone|nonek#nonet1t11t1t11|nonenone|t1t1t1|t1t1t41.t1|t1t1t1t41.t2none|t1t1t1|nonet1t1t1|t1t1t1t1t1t1|kt1t1t1t1t1t1t1#nonet4t14t4t14t3t13t3t13t2t12t2t12t1t11t1t11|nonenonet3t3t1t3t2none|t1t1t1t1t1t1t2t2t1|t4t3t2t1t1t41.t1|t4t3t3t3t43.t2t2t1t1t1t41.t2t2t2t2t42.t2|t3t3t1|t2t2t1t1t1t1|t1t1t1t1t1t1|kt4t4t1t3t3t3t1t2t2t2t1t1t1t1t1t1t1t1t1
type Hold =
    | Hold(Str, Int -> Str)
    | Two(Str, Str, Int -> Str)
    | None0

let tx i = "t" + Ashes.Text.fromInt(i)

let mk i =
    (let s = tx(i + 40)
    in
        given (j: Int) -> s + "." + tx(j))

let show st =
    match st with
        | Hold(s, f) -> s + f(1)
        | Two(a, b, f) -> a + b + f(2)
        | None0 -> "none"

let recursive two (i: Int) (sum: Str) (st: Hold) =
    if i == 0
    then sum + show(st)
    else
        let t = tx(i)
        in
            let u = tx(i + 10)
            in
                let r =
                    Two(t)(u)(given (j: Int) -> t + u)
                in two(i - 1)(sum + show(st))(r)

let recursive br (i: Int) (sum: Str) (st: Hold) =
    if i == 0
    then sum + show(st)
    else
        let t = tx(i)
        in
            let r =
                if i % 3 == 0
                then
                    Hold(t)(given (j: Int) -> t + tx(j))
                else
                    if i % 3 == 1
                    then None0
                    else
                        Hold(tx(i + 1))(given (j: Int) -> t)
            in br(i - 1)(sum + show(st))(r)

let recursive keep (i: Int) (acc: List(Hold)) (st: Hold) =
    if i == 0
    then
        show(st) + (match acc with
            | x :: y :: _ -> show(x) + show(y)
            | _ -> "")
    else
        let t = tx(i)
        in
            let r =
                Hold(t)(given (j: Int) -> t + tx(j))
            in keep(i - 1)(r :: acc)(r)

let recursive clo (i: Int) (sum: Str) (st: Hold) =
    if i == 0
    then sum + show(st)
    else
        let t = tx(i)
        in
            let f = mk(i)
            in
                let r = Hold(t)(f)
                in clo(i - 1)(sum + t)(r)

let recursive clot (i: Int) (sum: Str) (st: Hold) =
    if i == 0
    then sum + show(st)
    else
        let t = tx(i)
        in
            let f = mk(i)
            in
                let r =
                    Two(t)(t)(given (j: Int) -> t + f(j))
                in
                    if i % 2 == 0
                    then clot(i - 1)(sum + t)(r)
                    else clot(i - 1)(sum + show(r))(st)

let recursive ex (i: Int) (st: Hold) =
    if i == 0
    then st
    else
        let t = tx(i)
        in
            let r =
                Hold(t)(given (j: Int) -> t + tx(j))
            in
                if i == 3
                then r
                else ex(i - 1)(r)

let recursive swap (i: Int) (a: Hold) (b: Hold) =
    if i == 0
    then show(a) + show(b)
    else
        let t = tx(i)
        in
            let r =
                Hold(t)(given (j: Int) -> t + tx(j))
            in swap(i - 1)(b)(r)

let recursive both (i: Int) (a: Hold) (b: Hold) =
    if i == 0
    then show(a) + show(b)
    else
        let t = tx(i)
        in
            let r =
                Hold(t)(given (j: Int) -> t + tx(j))
            in both(i - 1)(r)(r)

let recursive kept (i: Int) (sum: Str) (st: Hold) (k: Int -> Str) =
    if i == 0
    then sum + show(st) + k(1)
    else
        let t = tx(i)
        in
            let r =
                Hold(t)(given (j: Int) -> t + tx(j))
            in
                kept(i - 1)(sum + k(i))(r)(given (j: Int) -> show(r) + tx(j))

let all n =
    two(n)("")(None0) + "|" + br(n)("")(None0) + "|" + keep(n)([])(None0) + "|" + clo(n)("")(None0) + "|" + clot(n)("")(None0) + "|" + show(ex(n)(None0)) + "|" + swap(n)(None0)(None0) + "|" + both(n)(None0)(None0) + "|" + kept(n)("")(None0)(given (j: Int) -> "k")

Ashes.IO.print(all(0) + "#" + all(1) + "#" + all(4))
