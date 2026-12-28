// The loop of an async helper lost a race while a text chosen by an if waited: the frame releases the let's word, not the arms' slots the text passed through.
// expect: text2text4|slow|text2|text2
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

let chosen (n: Int) =
    async(let recursive go (i: Int) (s: Str) =
        if i == 0
        then s
        else
            let q =
                if i % 2 == 0
                then tx(i) + s
                else s
            in
                match await Ashes.Task.sleep(0) with
                    | Error(_) -> q
                    | Ok(_) -> go(i - 1)(q)
    in go(n)(""))

Ashes.IO.print(run(chosen(4)) + "|" + run(Ashes.Task.race([slow(0), chosen(50)])) + "|" + run(Ashes.Task.race([chosen(3), chosen(2)])) + "|" + run(Ashes.Task.race([chosen(5), slow(20), chosen(3)])))
