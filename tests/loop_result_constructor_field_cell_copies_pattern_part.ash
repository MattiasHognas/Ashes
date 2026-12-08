// expect: s3,s8, s4,s9, s2,s7,|s1,s6,| absent 1000 3500
type Look =
    | Absent
    | Many(List(Str))
    | Groups(List(List(Str)))

let recursive findCell (k: Int) (owners: List(List(Str))) =
    match owners with
        | [] -> Absent
        | (h :: t) :: rest ->
            if k == 1
            then Many(h :: t)
            else findCell(k - 1)(rest)
        | [] :: rest -> findCell(k)(rest)

let recursive findGroups (k: Int) (owners: List(List(Str))) =
    match owners with
        | [] -> Absent
        | b :: rest ->
            if k == 1
            then Groups(b :: rest)
            else findGroups(k - 1)(rest)

let nm (i: Int) = "s" + Ashes.Text.fromInt(i)

let recursive mk (i: Int) =
    if i == 0
    then []
    else [nm(i), nm(i + 5)] :: mk(i - 1)

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(nm(n) :: acc)

let recursive join (xs: List(Str)) =
    match xs with
        | [] -> ""
        | x :: rest -> x + "," + join(rest)

let recursive joinAll (xss: List(List(Str))) =
    match xss with
        | [] -> ""
        | xs :: rest -> join(xs) + "|" + joinAll(rest)

let show (l: Look) =
    match l with
        | Absent -> "absent"
        | Many(xs) -> join(xs)
        | Groups(xss) -> joinAll(xss)

let count (l: Look) =
    match l with
        | Absent -> 0
        | Many(xs) -> Ashes.Collection.List.length(xs)
        | Groups(xss) -> Ashes.Collection.List.length(xss)

let recursive repeat (n: Int) (total: Int) =
    if n == 0
    then total
    else
        repeat(n - 1)(total + count(4
        |> mk
        |> findCell(1 + n % 4)) + count(4
        |> mk
        |> findGroups(3 + n % 2)) + count(4
        |> mk
        |> findCell(9)))

let a =
    4
    |> mk
    |> findCell(2)

let b =
    4
    |> mk
    |> findCell(1)

let c =
    4
    |> mk
    |> findGroups(3)

let d =
    4
    |> mk
    |> findGroups(9)

let other = churn(1000)([])

Ashes.IO.print(show(a) + " " + show(b) + " " + show(c) + " " + show(d) + " " + Ashes.Text.fromInt(other) + " " + Ashes.Text.fromInt(repeat(1000)(0)))
