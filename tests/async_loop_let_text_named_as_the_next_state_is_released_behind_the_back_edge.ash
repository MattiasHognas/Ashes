// A text bound in front of an await and named behind it as the next state of an async helper's loop: the let's release stands behind the back edge that takes the state over.
// expect: text1!|text1text2text3|text1!text1!|text2?text1!|text1text2text3|6|text2!text1h|text1!text1text1!text1!,text2!|text1text1text1
import Ashes.Task
type Hold =
    | Hold(Str, Int -> Str)

let tx (i: Int) = "text" + Ashes.Text.fromInt(i)

let run t =
    match Ashes.Task.run(t) with
        | Ok(s) -> s
        | Error(_) -> "error"

let replaced (n: Int) =
    async(let recursive go (i: Int) (s: Str) =
        if i == 0
        then s
        else
            let q = tx(i) + "!"
            in
                match await Ashes.Task.sleep(0) with
                    | Error(_) -> q
                    | Ok(_) -> go(i - 1)(q)
    in go(n)(""))

let grown (n: Int) =
    async(let recursive go (i: Int) (s: Str) =
        if i == 0
        then s
        else
            let q = tx(i) + s
            in
                match await Ashes.Task.sleep(0) with
                    | Error(_) -> go(i - 1)(q)
                    | Ok(_) -> go(i - 1)(q)
    in go(n)(""))

let twice (n: Int) =
    async(let recursive go (i: Int) (s: Str) (u: Str) =
        if i == 0
        then s + u
        else
            let q = tx(i) + "!"
            in
                match await Ashes.Task.sleep(0) with
                    | Error(_) -> q
                    | Ok(_) -> go(i - 1)(q)(q)
    in go(n)("")(""))

let two (n: Int) =
    async(let recursive go (i: Int) (s: Str) (u: Str) =
        if i == 0
        then s + u
        else
            let q = tx(i) + "!"
            in
                let r = tx(i + 1) + "?"
                in
                    match await Ashes.Task.sleep(0) with
                        | Error(_) -> q
                        | Ok(_) -> go(i - 1)(r)(q)
    in go(n)("")(""))

let waiting (n: Int) =
    async(let recursive go (i: Int) (s: Str) =
        if i == 0
        then s
        else
            let q = tx(i) + s
            in
                match await Ashes.Task.sleep(0) with
                    | Error(_) -> q
                    | Ok(_) ->
                        match await Ashes.Task.sleep(0) with
                            | Error(_) -> q
                            | Ok(_) -> go(i - 1)(q)
    in go(n)(""))

let binary (n: Int) =
    async(let recursive go (i: Int) (s: Bytes) =
        if i == 0
        then
            s
            |> Ashes.Byte.length
            |> Ashes.Text.fromInt
        else
            let q = Ashes.Byte.fromText(tx(i) + "!")
            in
                match await Ashes.Task.sleep(0) with
                    | Error(_) -> "error"
                    | Ok(_) -> go(i - 1)(q)
    in
        ""
        |> Ashes.Byte.fromText
        |> go(n))

let inOneArm (n: Int) =
    async(let recursive go (i: Int) (s: Str) (st: Hold) =
        if i == 0
        then
            match st with
                | Hold(h, _) -> s + h
        else
            match await Ashes.Task.sleep(0) with
                | Error(_) -> "error"
                | Ok(_) ->
                    let t = tx(i)
                    in
                        if i % 2 == 0
                        then
                            let q = t + "!"
                            in
                                match await Ashes.Task.sleep(0) with
                                    | Error(_) -> q
                                    | Ok(_) -> go(i - 1)(q)(st)
                        else go(i - 1)(s + t)(st)
    in
        (given (j: Int) -> "z")
        |> Hold("h")
        |> go(n)(""))

let held (n: Int) =
    async(let recursive go (i: Int) (s: Str) (st: Hold) (xs: List(Str)) =
        if i == 0
        then
            match st with
                | Hold(h, f) -> s + h + f(1) + Ashes.Text.join(",")(xs)
        else
            let t = tx(i)
            in
                match await Ashes.Task.sleep(0) with
                    | Error(_) -> t
                    | Ok(_) ->
                        let q = t + "!"
                        in
                            match await Ashes.Task.sleep(0) with
                                | Error(_) -> q
                                | Ok(_) ->
                                    go(i - 1)(q)(Hold(t)(given (j: Int) -> q))(q :: xs)
    in
        go(n)("")(Hold("h")(given (j: Int) -> "z"))([]))

Ashes.IO.print(run(replaced(3)) + "|" + run(grown(3)) + "|" + run(twice(3)) + "|" + run(two(3)) + "|" + run(waiting(3)) + "|" + run(binary(3)) + "|" + run(inOneArm(3)) + "|" + run(held(2)) + "|" + run(grown(1)) + run(grown(1)) + run(grown(1)))
