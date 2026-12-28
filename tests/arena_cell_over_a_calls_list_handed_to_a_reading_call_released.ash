// expect: 600 592 492 492
let str (n: Int) = "s" + Ashes.Text.fromInt(n)

let recursive said xs acc =
    match xs with
        | [] -> acc
        | Ok(g) :: rest -> said(rest)(acc + g(Unit))
        | Error(e) :: rest -> said(rest)(acc + e)

let recursive counted xs (acc: Int) =
    match xs with
        | [] -> acc
        | Ok(g) :: rest ->
            counted(rest)(acc + Ashes.Text.length(g(Unit)))
        | Error(e) :: rest -> counted(rest)(acc + Ashes.Text.length(e))

let recursive fails (n: Int) =
    if n <= 0
    then []
    else
        Error(str(n)) :: fails(n - 1)

let recursive one (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        one(i - 1)(acc + Ashes.Text.length(let n = i % 4
        in
            said(Ok(given (u: Unit) -> str(n)) :: fails(2))("")))

let recursive two (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        two(i - 1)(acc + Ashes.Text.length(said(Ok(given (u: Unit) -> str(i)) :: Error("e") :: fails(i % 3))("")))

let recursive plain (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        plain(i - 1)(acc + counted(Ok(given (u: Unit) -> str(i)) :: fails(i % 3))(0))

let recursive chosen (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        chosen(i - 1)(acc + counted(Ok(given (u: Unit) -> str(i)) :: (if i % 2 == 0
        then fails(2)
        else []))(0))

Ashes.IO.print(Ashes.Text.fromInt(one(100)(0)) + " " + Ashes.Text.fromInt(two(100)(0)) + " " + Ashes.Text.fromInt(plain(100)(0)) + " " + Ashes.Text.fromInt(chosen(100)(0)))
