// The loop of an async helper lost a race: the frame's words for texts a turn had released already are not released again, and neither is a text two awaits of one turn read.
// expect: text1|text2text1|text5text5text5text5text5|text3state2text3text2state1text2text1state1text1text1state0text1
import Ashes.Task
type Hold =
    | Hold(Str, Int -> Str)

let tx (i: Int) = "text" + Ashes.Text.fromInt(i)

let run t =
    match Ashes.Task.run(t) with
        | Ok(s) -> s
        | Error(_) -> "error"

let summing (n: Int) =
    async(let recursive go (i: Int) (sum: Str) =
        if i == 0
        then sum
        else
            match await Ashes.Task.sleep(0) with
                | Ok(_) ->
                    let t = tx(i)
                    in go(i - 1)(sum + t)
                | Error(_) -> "error"
    in go(n)(""))

let twice (n: Int) =
    async(let recursive go (i: Int) (sum: Str) =
        if i == 0
        then sum
        else
            let t = tx(i)
            in
                let size = Ashes.Text.byteLength(t)
                in
                    match await Ashes.Task.sleep(0) with
                        | Error(_) -> "error"
                        | Ok(_) ->
                            let q = tx(size)
                            in
                                match await Ashes.Task.sleep(0) with
                                    | Error(_) -> q
                                    | Ok(_) -> go(i - 1)(sum + q)
    in go(n)(""))

let holding (n: Int) =
    async(let recursive go (i: Int) (sum: Str) (st: Hold) (next: Int -> Str) =
        if i == 0
        then
            match st with
                | Hold(s, f) -> sum + s + f(1) + next(0)
        else
            match await Ashes.Task.sleep(0) with
                | Ok(_) ->
                    let t = tx(i)
                    in
                        let r =
                            Hold(t)(given (j: Int) -> "state" + Ashes.Text.fromInt(j) + t)
                        in
                            go(i - 1)(sum + next(i))(r)(given (j: Int) ->
                                match r with
                                    | Hold(s, f) -> s + f(j))
                | Error(_) -> "error"
    in
        go(n)("")(Hold("")(given (j: Int) -> ""))(given (j: Int) -> ""))

Ashes.IO.print(run(Ashes.Task.race([summing(4), summing(1), summing(7)])) + "|" + run(Ashes.Task.race([summing(40), summing(2)])) + "|" + run(Ashes.Task.race([twice(5), twice(50)])) + "|" + run(Ashes.Task.race([holding(3), holding(30)])))
