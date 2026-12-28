// A call of an async loop inside a function runs the loop to its end within the call, outside the async
// body the function is written in, so a loop that forks is refused there like the fork itself.
// expect-compile-error: 'loop', which forks, is called in a function inside it
import Ashes.IO
import Ashes.Task
import Ashes.Text
let failed m = Ashes.Task.fromResult(Error(m))

let late ms m =
    async(match await Ashes.Task.sleep(ms) with
        | Error(e) -> await failed(e)
        | Ok(_) -> await failed(m))

let show t =
    Ashes.IO.print(match Ashes.Task.run(t) with
        | Ok(n) -> "Ok " + Ashes.Text.fromInt(n)
        | Error(m) -> "Error " + m)

(let recursive loop i =
    match await Ashes.Task.sleep(1) with
        | Error(_) -> 0
        | Ok(_) ->
            if i == 0
            then
                let _c =
                    await Ashes.Task.fork(failed("boom"))
                in 7
            else loop(i - 1)
in
    let f x = loop(x) + 1
    in f(2))
|> async
|> show
