// expect: 280
// A producer of numbers hands itself Some(list), and its last step reads the parts of that list.
let recursive compute (n: Int) =
    if n <= 0
    then []
    else Some("r" + Ashes.Text.fromInt(n)) :: compute(n - 1)

let recursive names (reaches: List(Maybe(Str))) =
    match reaches with
        | [] -> ""
        | Some(name) :: rest -> name + names(rest)
        | None :: rest -> "-" + names(rest)

let recursive walk (n: Int) (known: Maybe(List(Maybe(Str)))) =
    if n <= 0
    then
        match known with
            | Some(first :: more) -> [Ashes.Text.byteLength(names([first]) + names(more))]
            | _ -> []
    else
        let reaches =
            match known with
                | Some(found) -> found
                | _ -> compute(3)
        in
            Ashes.Text.byteLength(names(reaches)) :: walk(n - 1)(Some(reaches))

let recursive total (xs: List(Int)) (acc: Int) =
    match xs with
        | [] -> acc
        | x :: rest ->
            total(rest)(acc + Ashes.Text.byteLength(Ashes.Text.fromInt(x)))

let recursive lp (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        lp(i - 1)(acc + total(walk(i % 5)(None))(0))

0
|> lp(100)
|> Ashes.Text.fromInt
|> Ashes.IO.print
