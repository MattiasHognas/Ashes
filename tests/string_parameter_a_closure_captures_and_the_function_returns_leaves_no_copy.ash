// expect: key3a|key4/key4!|short key5|key6key6-key6|key7:key7|key8?key8|key9?key9key9,key9|1092key3
import Ashes.IO
import Ashes.Text
let build (n: Int) = "key" + Ashes.Text.fromInt(n)

let applied (value: Str) =
    (let f =
        given (x: Str) -> value + x
    in
        let _ =
            "a"
            |> f
            |> Ashes.IO.write
        in value)

let twice (value: Str) =
    (let f =
        given (x: Str) -> value + x
    in
        let g =
            given (x: Str) -> f(x) + value
        in
            let _ = Ashes.IO.write(g("/") + "!")
            in value)

let arms (value: Str) =
    (let f =
        given (x: Str) -> x + value
    in
        if Ashes.Text.byteLength(value) > 100
        then value
        else
            let _ =
                "short "
                |> f
                |> Ashes.IO.write
            in value)

let handed (value: Str) use =
    (let _ =
        (given (x: Str) -> value + x + value)
        |> use
        |> Ashes.IO.write
    in value)

let identity (value: Str) =
    (let f =
        given (_: Int) -> value
    in
        let _ = Ashes.IO.write(f(1) + ":" + f(2))
        in value)

let kept (value: Str) =
    (let f =
        given (x: Str) -> value + x
    in
        let _ = Ashes.IO.write(f("?") + value)
        in (value, f))

let quiet (value: Str) =
    (let f =
        given (x: Str) -> value + x
    in
        let shown = f("")
        in
            let _ =
                Ashes.IO.write(if shown == "none"
                then shown
                else "")
            in value)

let recursive rounds (n: Int) (sum: Int) =
    if n == 0
    then sum
    else
        rounds(n - 1)(sum + Ashes.Text.byteLength(n
        |> build
        |> quiet))

let say text = Ashes.IO.write(text + "|")

let first =
    3
    |> build
    |> applied

let _ =
    (let _ = say("")
    in
        let _ =
            4
            |> build
            |> twice
        in
            let _ = say("")
            in
                let _ =
                    5
                    |> build
                    |> arms
                in
                    let _ = say("")
                    in
                        let last =
                            handed(build(6))(given (join: Str -> Str) -> join("") + "-")
                        in
                            let _ = say(last)
                            in
                                let _ =
                                    7
                                    |> build
                                    |> identity
                                in
                                    let _ = say("")
                                    in
                                        let _ =
                                            match 8
                                            |> build
                                            |> kept with
                                                | (text, join) -> say("")
                                        in
                                            match 9
                                            |> build
                                            |> kept with
                                                | (text, join) -> say(text + "," + join("")))

Ashes.IO.print(Ashes.Text.fromInt(rounds(200)(0)) + first)
