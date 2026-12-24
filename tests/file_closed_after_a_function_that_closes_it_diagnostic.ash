// expect-compile-error: ASH008
import Ashes.IO
import Ashes.IO.File
let shut n x = Ashes.IO.File.close(x)

let deep x =
    (let r = shut(1)(x)
    in 3)

match Ashes.IO.File.open("/etc/hostname") with
    | Error(m) -> Ashes.IO.print(m)
    | Ok(f) ->
        let a = deep(f)
        in
            let b = Ashes.IO.File.close(f)
            in Ashes.IO.print("twice")
