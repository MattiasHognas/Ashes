// expect: 4890
capability Show(a) =
    | show : a -> Str

provide Show(Int) =
    | show =
        given (n) -> Ashes.Text.fromInt(n)

capability Mk(a) =
    | mk : a -> List(Int)

provide Mk(Int) =
    | mk =
        given (n) -> [n, n + 1]

let recursive go i acc =
    if i == 1000
    then acc
    else
        let s = Show.show(i)
        in
            let l = Mk.mk(i)
            in go(i + 1)(acc + Ashes.Text.byteLength(s) + Ashes.Collection.List.length(l))

0
|> go(0)
|> Ashes.Text.fromInt
|> Ashes.IO.print
