// expect: 2000 10644 t11t1,t22t21t2,t33t32t31t3,t44t43t42t41t4, 3
// A recursive producer consing two or three cells onto its own call places every cell of the
// chain on the counted heap, so no counted cell points at an arena result and none is left behind.

type Ins =
    | Load(Int, Int)
    | Name(Str)
    | Other

let recursive mk (i: Int) =
    if i == 0
    then []
    else Load(i)(0) :: Load(i)(1) :: mk(i - 1)

let recursive mk3 (tag: Str) (i: Int) =
    if i == 0
    then [Name(tag)]
    else Name(tag + Ashes.Text.fromInt(i)) :: Load(i)(2) :: Other :: mk3(tag)(i - 1)

let scope (k: Int) =
    (let a = mk(k)
    in
        let b = mk3("t" + Ashes.Text.fromInt(k))(k)
        in (a, b))

let recursive gather (n: Int) (acc: List((List(Ins), List(Ins)))) =
    if n == 0
    then acc
    else gather(n - 1)(scope(n) :: acc)

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) :: [])

let recursive sum (xs: List(Ins)) (out: Int) (s: Str) =
    match xs with
        | [] -> (out, s)
        | Load(a, b) :: rest -> sum(rest)(out + a * 10 + b)(s)
        | Name(t) :: rest -> sum(rest)(out + 1)(s + t)
        | Other :: rest -> sum(rest)(out + 1000)(s)

let recursive total (xs: List((List(Ins), List(Ins)))) (n: Int) (s: Str) =
    match xs with
        | [] -> Ashes.Text.fromInt(n) + " " + s
        | (a, b) :: rest ->
            match sum(a)(0)("") with
                | (x, _) ->
                    match sum(b)(0)("") with
                        | (y, t) -> total(rest)(n + x + y)(s + t + ",")

let kept = gather(4)([])

let c = churn(1000)([])

let base = mk(0)

let base3 = mk3("z")(0)

let c2 = churn(1000)([])

type Op =
    | Read(Int, Int)
    | Skip

let recursive mkOps (i: Int) =
    if i == 0
    then []
    else Read(i)(0) :: Skip :: mkOps(i - 1)

let recursive countOps (xs: List(Op)) (n: Int) =
    match xs with
        | [] -> n
        | _ :: rest -> countOps(rest)(n + 1)

let run (i: Int) =
    countOps(mkOps(10))(0)

let recursive loop (n: Int) (total: Int) =
    if n == 0
    then total
    else loop(n - 1)(total + run(n))

Ashes.IO.print(Ashes.Text.fromInt(loop(100)(0)) + " " + total(kept)(0)("") + " " + Ashes.Text.fromInt(c + c2 + Ashes.Collection.List.length(base) + Ashes.Collection.List.length(base3)))
