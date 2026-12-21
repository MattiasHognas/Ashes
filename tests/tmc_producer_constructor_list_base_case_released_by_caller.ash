// expect: 8100 5772 1641 1
// A tail-modulo-cons producer whose base case is a list literal of a constructor type the
// ownership contract does not admit copies that list onto the counted heap on both close-out
// branches, so the caller releases the counted spine it receives.

type Op =
    | Read(Int, Int)
    | Skip

let recursive mk (i: Int) =
    if i == 0
    then [Read(0)(0)]
    else Read(i)(0) :: mk(i - 1)

let recursive withTail (xs: List(Int)) (extra: List(Op)) =
    match xs with
        | [] -> extra
        | x :: rest -> Read(x)(1) :: withTail(rest)(extra)

let fresh (k: Int) = Read(k)(9) :: Skip :: mk(k)

let build (k: Int) =
    (let extra = fresh(k)
    in
        let ys = withTail([k, k + 1])(extra)
        in
            let zs = withTail([])(extra)
            in (ys, zs))

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) :: [])

let recursive sum (xs: List(Op)) (out: Int) =
    match xs with
        | [] -> out
        | Read(a, b) :: rest -> sum(rest)(out * 3 + a + b)
        | Skip :: rest -> sum(rest)(out + 7)

let run (i: Int) =
    sum(mk(3))(0) - sum(mk(2))(0)

let recursive loop (n: Int) (total: Int) =
    if n == 0
    then total
    else loop(n - 1)(total + run(n))

let main (u: Int) =
    (let p = build(3 + u)
    in
        let q = mk(u)
        in
            let c = churn(1000)([])
            in
                match p with
                    | (ys, zs) ->
                        Ashes.Text.fromInt(loop(100)(0)) + " " + Ashes.Text.fromInt(sum(ys)(0)) + " " + Ashes.Text.fromInt(sum(zs)(0)) + " " + Ashes.Text.fromInt(sum(q)(0) + c))

0
|> main
|> Ashes.IO.print
