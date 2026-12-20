// expect: 14
// A producer's counted list of a constructor type the contract does not admit, pushed onto an
// arena accumulator of such lists, is copied into the arena cell and the original released.

type Op =
    | Read(Int, Int)
    | Skip

let recursive mkOps (i: Int) =
    if i == 0
    then []
    else Read(i)(0) :: Skip :: mkOps(i - 1)

let scope (k: Int) =
    (let xs = mkOps(k)
    in
        match xs with
            | _ :: rest -> rest
            | [] -> [])

let recursive gather (n: Int) (acc: List(List(Op))) =
    if n == 0
    then acc
    else gather(n - 1)(scope(n) :: acc)

let recursive count (xs: List(Op)) (n: Int) =
    match xs with
        | [] -> n
        | _ :: rest -> count(rest)(n + 1)

let recursive total (xs: List(List(Op))) (n: Int) =
    match xs with
        | [] -> n
        | x :: rest -> total(rest)(n * 11 + count(x)(0))

0
|> total(gather(2)([]))
|> Ashes.Text.fromInt
|> Ashes.IO.print
