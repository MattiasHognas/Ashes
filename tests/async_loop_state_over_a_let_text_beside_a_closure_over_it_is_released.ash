// The loop of an async helper builds its next state over a text a let holds, and a closure over that state: the texts are released when the loop ends.
// expect: hzk1#k1text1text1text1text1text1text1#k2text2text2text1text1text1text1text1text1text1#k7text7text7text6text6text6text5text5text5text4text4text4text3text3text3text2text2text2text1text1text1text1text1text1text1
import Ashes.Task
type Rec =
    | Rec(Str, List(Str))

type Hold =
    | Hold(Str, Int -> Str)

let size s = Ashes.Text.byteLength(s)

let tx i = "text" + Ashes.Text.fromInt(i)

let join xs = Ashes.Text.join(",")(xs)

let show r =
    match r with
        | Rec(a, b) -> a + "/" + join(b)

let run t =
    match Ashes.Task.run(t) with
        | Ok(n) -> n
        | Error(_e2) -> "err"

let a n =
    async(let recursive go (i: Int) (sum: Str) (st: Hold) (k: Int -> Str) =
        if i == 0
        then
            match st with
                | Hold(s, f) -> sum + s + f(1) + k(1)
        else
            match await Ashes.Task.sleep(0) with
                | Ok(_u) ->
                    let t = tx(i)
                    in
                        let r =
                            Hold(t)(given (j: Int) -> t + tx(j))
                        in
                            go(i - 1)(sum + k(i))(r)(given (j: Int) ->
                                match r with
                                    | Hold(s, f) -> s + f(j))
                | Error(_e) -> "e"
    in
        go(n)("")(Hold("h")(given (j: Int) -> "z"))(given (j: Int) -> "k" + Ashes.Text.fromInt(j)))

Ashes.IO.print(run(a(0)) + "#" + run(a(1)) + "#" + run(a(2)) + "#" + run(a(7)))
