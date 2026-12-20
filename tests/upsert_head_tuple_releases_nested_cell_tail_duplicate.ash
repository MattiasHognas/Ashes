// expect: 1:s10,s11, 2:s50,s12, 3:s13, 3:x,s23, 1300
let recursive withSlotLoad (slot: Int) (target: Str) (loads: List((Int, List(Str)))) =
    match loads with
        | [] -> [(slot, [target])]
        | (candidate, temps) :: rest ->
            if candidate == slot
            then (candidate, target :: temps) :: rest
            else (candidate, temps) :: withSlotLoad(slot)(target)(rest)

let recursive loopTuple (n: Int) (acc: List(Str)) (loads: List((Int, List(Str)))) =
    match loads with
        | [] -> (n, acc)
        | (candidate, temps) :: rest ->
            if candidate == n
            then (candidate, "x" :: temps)
            else loopTuple(n)(acc)(rest)

let nm (i: Int) = "s" + Ashes.Text.fromInt(i)

let fresh (i: Int) = [(1, [nm(i), nm(i + 1)]), (2, [nm(i + 2)]), (3, [nm(i + 3)])]

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(nm(n) :: acc)

let recursive join (xs: List(Str)) =
    match xs with
        | [] -> ""
        | x :: rest -> x + "," + join(rest)

let recursive showAll (loads: List((Int, List(Str)))) =
    match loads with
        | [] -> ""
        | (slot, temps) :: rest -> Ashes.Text.fromInt(slot) + ":" + join(temps) + " " + showAll(rest)

let kept =
    10
    |> fresh
    |> withSlotLoad(2)(nm(50))

let kept2 =
    20
    |> fresh
    |> loopTuple(3)([])

let other = churn(1000)([])

let recursive repeat (n: Int) (total: Int) =
    if n == 0
    then total
    else
        repeat(n - 1)(total + Ashes.Collection.List.length(n
        |> fresh
        |> withSlotLoad(1 + n % 3)(nm(n))))

match kept2 with
    | (c, t) -> Ashes.IO.print(showAll(kept) + Ashes.Text.fromInt(c) + ":" + join(t) + " " + Ashes.Text.fromInt(other + repeat(100)(0)))
