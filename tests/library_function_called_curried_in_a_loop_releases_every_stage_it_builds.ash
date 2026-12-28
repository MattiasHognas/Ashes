// expect: 14000
let recursive member (x: Int) (xs: List(Int)) =
    match xs with
        | [] -> false
        | y :: rest -> y == x || member(x)(rest)

let probe (items: List(Int)) =
    (let seen = [3]
    in
        let recursive find list idx acc =
            match list with
                | [] -> acc
                | x :: tail ->
                    if member(x)(seen)
                    then find(tail)(idx + 1)(acc + idx + 1)
                    else find(tail)(idx + 1)(acc)
        in find(items)(0)(0))

let recursive rounds (n: Int) (total: Int) =
    if n == 0
    then total
    else
        rounds(n - 1)(total + probe([1, 2, 3, 4, 5]) + Ashes.Text.length(Ashes.Text.drop("hello")(1)))

0
|> rounds(2000)
|> Ashes.Text.fromInt
|> Ashes.IO.print
