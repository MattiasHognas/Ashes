// expect: t900zz t901zz - # t0z t0z t04 # t0z t7z t45 # t0z t7z t55 # 2316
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
    |> fresh(0)(n)) + " " + views(0)(n)("-")

let recursive rounds i acc =
    if i == 200
    then acc
    else
        rounds(i + 1)(acc + Ashes.Text.byteLength(shown(i % 7)))

Ashes.IO.print(shown(0) + " # " + shown(1) + " # " + shown(5) + " # " + shown(6) + " # " + Ashes.Text.fromInt(rounds(0)(0)))
