import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.nio.file.Path;
import java.util.List;
import org.apache.sshd.core.CoreModuleProperties;
import org.apache.sshd.server.Environment;
import org.apache.sshd.server.ExitCallback;
import org.apache.sshd.server.SshServer;
import org.apache.sshd.server.channel.ChannelSession;
import org.apache.sshd.server.command.Command;
import org.apache.sshd.server.config.keys.AuthorizedKeysAuthenticator;
import org.apache.sshd.server.forward.AcceptAllForwardingFilter;
import org.apache.sshd.server.keyprovider.SimpleGeneratorHostKeyProvider;
import org.apache.sshd.server.shell.ProcessShellFactory;

/** An SSH server on loopback: MinaServer PORT. It takes the mock account of the other servers. */
public final class MinaServer {
    public static void main(String[] arguments) throws Exception {
        var server = SshServer.setUpDefaultServer();
        server.setHost("127.0.0.1");
        server.setPort(Integer.parseInt(arguments[0]));
        var keys = new SimpleGeneratorHostKeyProvider();
        keys.setAlgorithm("EC");
        keys.setKeySize(256);
        server.setKeyPairProvider(keys);
        server.setPasswordAuthenticator(
                (user, password, session) -> user.equals("tester") && password.equals("mock-password"));
        server.setPublickeyAuthenticator(new AuthorizedKeysAuthenticator(Path.of("/keys/authorized_keys")));
        server.setForwardingFilter(AcceptAllForwardingFilter.INSTANCE);
        server.setShellFactory(new ProcessShellFactory("/bin/sh", List.of("/bin/sh", "-i")));
        server.setCommandFactory((channel, command) -> {
            if (command.equals("exec /hangup")) {
                channel.getSession().close(true);
            }
            if (command.equals("cat")) {
                return new Echo();
            }
            return new ProcessShellFactory(command, List.of("/bin/sh", "-c", command)).createShell(channel);
        });
        CoreModuleProperties.REKEY_BYTES_LIMIT.set(server, 5_000_000L);
        server.start();
        Thread.currentThread().join();
    }

    /** Stands for cat. The library copies both directions of a process in one thread, which blocks for good on much data. */
    private static final class Echo implements Command {
        private InputStream input;
        private OutputStream output;
        private ExitCallback ended;

        @Override
        public void setInputStream(InputStream input) {
            this.input = input;
        }

        @Override
        public void setOutputStream(OutputStream output) {
            this.output = output;
        }

        @Override
        public void setErrorStream(OutputStream errors) {
            // It has none.
        }

        @Override
        public void setExitCallback(ExitCallback ended) {
            this.ended = ended;
        }

        @Override
        public void start(ChannelSession channel, Environment environment) {
            new Thread(this::copy).start();
        }

        @Override
        public void destroy(ChannelSession channel) {
            // The end of the channel ends both streams, and so the thread.
        }

        private void copy() {
            var buffer = new byte[32 * 1024];
            try {
                int count;
                while ((count = input.read(buffer)) >= 0) {
                    output.write(buffer, 0, count);
                    output.flush();
                }
                ended.onExit(0);
            } catch (IOException e) {
                ended.onExit(1);
            }
        }
    }
}
