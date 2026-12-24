// expect: 12:key3|key3/key30|key4|key5|long-enough-key6|key7|key8,key8,key7,key7|ey9|key10key10|100
import Ashes.IO
import Ashes.Collection.List
import Ashes.Text
type Named =
    | name: Str
    | count: Int

let build (n: Int) = "key" + Ashes.Text.fromInt(n)

let written (value: Str) =
    (let _ = Ashes.IO.write("")
    in value)

let labelled (label: Str) (value: Str) =
    (let _ = Ashes.IO.write(label)
    in value)

let behindTwo (value: Str) =
    (let shown = value + "/"
    in
        let _ = Ashes.IO.write(shown + value + "0|")
        in value)

let stored (value: Str) =
    (let named = Named(name = value, count = 1)
    in
        let _ = Ashes.IO.write(named.name + "|")
        in value)

let arms (value: Str) =
    (let _ = Ashes.IO.write("")
    in
        if Ashes.Text.byteLength(value) > 100
        then value
        else
            let _ = Ashes.IO.write("")
            in value)

let other (value: Str) =
    (let _ = Ashes.IO.write("")
    in
        if Ashes.Text.byteLength(value) > 100
        then value
        else "long-enough-" + value)

let recursive kept (n: Int) (acc: List(Str)) =
    if n == 6
    then acc
    else
        kept(n - 1)(written(n
        |> build
        |> written) :: written(build(n)) :: acc)

let recursive rounds (n: Int) (sum: Int) =
    if n == 0
    then sum
    else
        rounds(n - 1)(sum + Ashes.Text.byteLength(1
        |> build
        |> labelled("")) - 3)

let show text = Ashes.IO.write(text + "|")

let a =
    3
    |> build
    |> labelled("12:")
    |> show

let b =
    3
    |> build
    |> behindTwo
    |> Ashes.Text.byteLength

let c =
    4
    |> build
    |> stored
    |> Ashes.Text.byteLength

let d =
    5
    |> build
    |> arms
    |> show

let e =
    6
    |> build
    |> other
    |> show

// The caller keeps the text it hands over.
let named (n: Int) =
    (let own = build(n)
    in
        let back = written(own)
        in
            if back == own
            then own
            else "changed")

let f =
    7
    |> named
    |> show

let g =
    []
    |> kept(8)
    |> Ashes.Collection.List.reverse
    |> Ashes.Text.join(",")
    |> show

// A view of a text, and a literal.
let h =
    match 9
    |> build
    |> Ashes.Text.unconsText with
        | Some((_, rest)) ->
            rest
            |> written
            |> show
        | None ->
            "none"
            |> written
            |> show

let i =
    (let one =
        10
        |> build
        |> written
    in show(one + written(one)))

0
|> rounds(100)
|> Ashes.Text.fromInt
|> Ashes.IO.print
