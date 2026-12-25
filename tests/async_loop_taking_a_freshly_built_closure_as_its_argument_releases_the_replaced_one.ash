// An async loop whose argument is a freshly built closure each round: the back edge rebuilds the
// closure in the iteration's arena, normalizes it onto the counted heap, and releases the closure
// it replaced. Without the per-iteration reset one live closure with its captured text leaks a round.
// expect: Ok done21
import Ashes.IO
import Ashes.Task
import Ashes.Text
let show t =
    Ashes.IO.print(match Ashes.Task.run(t) with
        | Ok(m) -> "Ok " + m
        | Error(m) -> "Error " + m)

let mkc n =
    (let s = "noise" + Ashes.Text.fromInt(n)
    in
        given (k) -> s + Ashes.Text.fromInt(k))

(let recursive loop i r sum =
    match await Ashes.Task.sleep(0) with
        | Error(_) -> "e"
        | Ok(_) ->
            if i == 0
            then "done" + Ashes.Text.fromInt(sum)
            else
                loop(i - 1)(mkc(i))(sum + Ashes.Text.byteLength(r(1)))
in
    loop(3)(mkc(9))(0))
|> async
|> show
