// expect: t900zz t901zz - 1000900 - # t0z t0z t04 2000900 10000007 # t0z t7z t45 4000942 10000047 # t0z t7z t55 4000942 10000057 # 5513
trait Adv(a) =
    | adv : a -> a -> a
    | size : a -> Int
    | shown : a -> Str

implement Adv(Bytes) =
    | adv =
        given (x) ->
            given (o) ->
                if Ashes.Byte.length(x) % 2 == 0
                then
                    3
                    |> Ashes.Byte.subView(x)(0)
                    |> Ashes.Byte.fromText
                else o
    | size =
        given (x) -> Ashes.Byte.length(x)
    | shown =
        given (x) -> Ashes.Byte.subView(x)(0)(2)

implement Adv(BigInt) =
    | adv =
        given (x) ->
            given (o) ->
                if x == o
                then o
                else x + o
    | size =
        given (x) ->
            x
            |> Ashes.Text.fromBigInt
            |> Ashes.Text.byteLength
    | shown =
        given (x) -> Ashes.Text.fromBigInt(x)

let big i = Ashes.Number.BigInt.fromInt(i + 1000000)

let recursive bigs i n st =
    if i == n
    then st
    else
        st
        |> Adv.adv(if i % 2 == 0
        then big(i * 7)
        else st)
        |> bigs(i + 1)(n)

let recursive bigViews i n acc =
    if i == n
    then acc
    else
        bigViews(i + 1)(n)(Adv.shown(big(i)) + Ashes.Text.fromInt(i * 7
        |> big
        |> Adv.size))

let shownBigs n =
    Ashes.Text.fromBigInt(900
    |> big
    |> bigs(0)(n)) + " " + bigViews(0)(n)("-")

let tx i = "t" + Ashes.Text.fromInt(i)

let mk i = Ashes.Byte.fromText(tx(i) + "zz")

let text b =
    b
    |> Ashes.Byte.length
    |> Ashes.Byte.subText(b)(0)

let recursive bytes i n st =
    if i == n
    then st
    else
        st
        |> Adv.adv(if i % 2 == 0
        then mk(i * 7)
        else st)
        |> bytes(i + 1)(n)

let recursive fresh i n st =
    if i == n
    then st
    else
        st
        |> Adv.adv(mk(i * 7))
        |> fresh(i + 1)(n)

let recursive views i n acc =
    if i == n
    then acc
    else
        views(i + 1)(n)(Adv.shown(mk(i)) + Ashes.Text.fromInt(i * 7
        |> mk
        |> Adv.size))

let shown n =
    text(900
    |> mk
    |> bytes(0)(n)) + " " + text(901
    |> mk
    |> fresh(0)(n)) + " " + views(0)(n)("-") + " " + shownBigs(n)

let recursive rounds i acc =
    if i == 200
    then acc
    else
        rounds(i + 1)(acc + Ashes.Text.byteLength(shown(i % 7)))

Ashes.IO.print(shown(0) + " # " + shown(1) + " # " + shown(5) + " # " + shown(6) + " # " + Ashes.Text.fromInt(rounds(0)(0)))
