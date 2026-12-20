// expect: s3,s8,|s3,s8,| s2,s7,|s1,s6,| s9, 1 s2,s7, 1000 3500
let recursive litAt (slot: Int) (owners: List(List(Str))) =
    match owners with
        | [] -> []
        | b :: rest ->
            if slot == 1
            then [b, b]
            else litAt(slot - 1)(rest)

let recursive consAt (slot: Int) (owners: List(List(Str))) =
    match owners with
        | [] -> []
        | b :: rest ->
            if slot == 1
            then b :: rest
            else consAt(slot - 1)(rest)

let recursive strAt (slot: Int) (names: List(Str)) =
    match names with
        | [] -> []
        | s :: rest ->
            if slot == 1
            then [s]
            else strAt(slot - 1)(rest)

let nm (i: Int) = "s" + Ashes.Text.fromInt(i)

let recursive mk (i: Int) =
    if i == 0
    then []
    else [nm(i), nm(i + 5)] :: mk(i - 1)

let recursive names (i: Int) =
    if i == 0
    then []
    else nm(i * 3) :: names(i - 1)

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

let recursive tupleAt (slot: Int) (owners: List(List(Str))) =
    match owners with
        | [] -> (-1, [])
        | b :: rest ->
            if slot == 1
            then (1, b)
            else tupleAt(slot - 1)(rest)

let sizes (i: Int) =
    (let x =
        4
        |> mk
        |> litAt(1 + i % 4)
        |> Ashes.Collection.List.length
    in
        let y =
            4
            |> mk
            |> consAt(1 + i % 4)
            |> Ashes.Collection.List.length
        in
            match 4
            |> mk
            |> tupleAt(1 + i % 4) with
                | (o, t) ->
                    x + y + o + Ashes.Collection.List.length(t) + Ashes.Collection.List.length(4
                    |> names
                    |> strAt(1 + i % 4)) - 5)

let recursive repeat (n: Int) (total: Int) =
    if n == 0
    then total
    else repeat(n - 1)(total + sizes(n))

let a =
    4
    |> mk
    |> litAt(2)

let b =
    4
    |> mk
    |> consAt(3)

let c =
    4
    |> names
    |> strAt(2)

let t =
    4
    |> mk
    |> tupleAt(3)

let other = churn(1000)([])

match t with
    | (o, tb) ->
        Ashes.IO.print(joinAll(a) + " " + joinAll(b) + " " + join(c) + " " + Ashes.Text.fromInt(o) + " " + join(tb) + " " + Ashes.Text.fromInt(other) + " " + Ashes.Text.fromInt(repeat(1000)(0)))
