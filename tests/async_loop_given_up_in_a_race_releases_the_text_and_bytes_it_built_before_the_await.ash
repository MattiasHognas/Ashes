// A task that lost a race while a text or bytes it had built itself waited for its await: the frame releases them.
// expect: text1!|slow|text1!|6|slow|6|text3!text4|slow
import Ashes.Task
let tx (i: Int) = "text" + Ashes.Text.fromInt(i)

let run t =
    match Ashes.Task.run(t) with
        | Ok(s) -> s
        | Error(_) -> "error"

let slow (n: Int) =
    async(match await Ashes.Task.sleep(n) with
        | Ok(_) -> "slow"
        | Error(_) -> "error")

let texts (n: Int) =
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

let once (n: Int) =
    async(let q = tx(n) + "!"
    in
        match await Ashes.Task.sleep(n) with
            | Error(_) -> q
            | Ok(_) -> q + tx(n + 1))

Ashes.IO.print(run(texts(4)) + "|" + run(Ashes.Task.race([slow(0), texts(50)])) + "|" + run(Ashes.Task.race([texts(4), texts(3)])) + "|" + run(binary(3)) + "|" + run(Ashes.Task.race([slow(0), binary(50)])) + "|" + run(Ashes.Task.race([binary(4), binary(3)])) + "|" + run(once(3)) + "|" + run(Ashes.Task.race([slow(0), once(50)])))
