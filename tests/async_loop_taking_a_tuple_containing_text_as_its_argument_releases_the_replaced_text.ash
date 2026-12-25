// An async loop whose argument is a tuple holding a text, destructured and rebuilt each round: the
// back edge normalizes the new tuple onto the counted heap, restores the loop-entry watermark,
// reclaims the abandoned chunks, and releases the replaced tuple field by field. Without the reset
// one live text leaks a round.
// expect: Ok noise2n4n3n2n1
import Ashes.IO
import Ashes.Task
import Ashes.Text
let show t =
    Ashes.IO.print(match Ashes.Task.run(t) with
        | Ok(m) -> "Ok " + m
        | Error(m) -> "Error " + m)

let mkt n = ("noise" + Ashes.Text.fromInt(n), n)

(let recursive loop i r =
    match await Ashes.Task.sleep(0) with
        | Error(_) -> "e"
        | Ok(_) ->
            if i == 0
            then
                match r with
                    | (a, _) -> a
            else
                loop(i - 1)(match r with
                    | (a, b) -> (a + "n" + Ashes.Text.fromInt(i), b))
in
    2
    |> mkt
    |> loop(4))
|> async
|> show
